import base64
import hashlib
import logging
import os
import queue
import secrets
import sys
import threading
import time
import traceback
import uuid
from contextlib import contextmanager
from contextvars import ContextVar
from datetime import datetime, timedelta, timezone
from typing import Any, Dict, List, Optional

import pymysql
import pymysql.cursors
from dotenv import load_dotenv
from fastapi import Body, Depends, FastAPI, Header, HTTPException, Query, Request
from fastapi.responses import JSONResponse
from pydantic import BaseModel
from pymysql.err import OperationalError

load_dotenv()

logger = logging.getLogger("pas4u.api")
_request_id: ContextVar[str] = ContextVar("request_id", default="-")

# --- CONFIGURATION ---
#https://generate-random.org/api-key-generator?count=1&length=128&type=mixed-numbers&prefix=

# Admin key protects maintenance endpoints such as device resets.
ADMIN_API_KEY = os.getenv("ADMIN_API_KEY")
SESSION_TTL_SECONDS = int(os.getenv("SESSION_TTL_SECONDS", 8 * 3600))
MAX_REQUEST_BYTES = int(os.getenv("MAX_REQUEST_BYTES", 32 * 1024 * 1024))
# How long a successful bearer-token lookup is cached. Keeps a burst of
# requests (autosave, status lookups) from hitting the database every time.
AUTH_CACHE_SECONDS = int(os.getenv("AUTH_CACHE_SECONDS", 15))

DB_CONFIG_DEV = {
    "host": os.getenv("DB_DEV_HOST"),
    "user": os.getenv("DB_DEV_USER"),
    "password": os.getenv("DB_DEV_PASSWORD"),
    "database": os.getenv("DB_DEV_DATABASE"),
    "port": int(os.getenv("DB_DEV_PORT", 3306))
}

DB_CONFIG_PROD = {
    "host": os.getenv("DB_PROD_HOST"),
    "user": os.getenv("DB_PROD_USER"),
    "password": os.getenv("DB_PROD_PASSWORD"),
    "database": os.getenv("DB_PROD_DATABASE"),
    "port": int(os.getenv("DB_PROD_PORT", 3306))
}

# --- SHARED HELPERS ---

def server_error(exc: Exception) -> HTTPException:
    """Log the real exception and return a generic 500 for the client.

    Called from an ``except`` block so the traceback is included in the log
    while stack traces and database details never reach the client.
    """
    context = sys._getframe(1).f_code.co_name
    logger.exception("Unhandled error in %s request_id=%s", context, _request_id.get())
    return HTTPException(status_code=500, detail="Internal server error")


class TtlCache:
    """Small thread-safe cache with per-entry expiry."""

    def __init__(self, ttl_seconds: int, max_entries: int = 2048):
        self._ttl = ttl_seconds
        self._max_entries = max_entries
        self._items: Dict[str, tuple[Any, float]] = {}
        self._lock = threading.Lock()

    def get(self, key: str):
        now = time.monotonic()
        with self._lock:
            entry = self._items.get(key)
            if entry is None:
                return None
            value, expires = entry
            if expires <= now:
                self._items.pop(key, None)
                return None
            return value

    def set(self, key: str, value: Any, ttl_seconds: Optional[int] = None):
        now = time.monotonic()
        with self._lock:
            if len(self._items) >= self._max_entries:
                # Drop expired entries, then the oldest one if still full.
                for k in [k for k, (_, exp) in self._items.items() if exp <= now]:
                    self._items.pop(k, None)
                if len(self._items) >= self._max_entries:
                    oldest = min(self._items, key=lambda k: self._items[k][1])
                    self._items.pop(oldest, None)
            self._items[key] = (value, now + (ttl_seconds if ttl_seconds is not None else self._ttl))

    def clear(self):
        with self._lock:
            self._items.clear()


class SlidingWindowRateLimiter:
    """Thread-safe in-process rate limiter (single server process)."""

    def __init__(self, limit: int, window_seconds: int):
        self._limit = limit
        self._window = window_seconds
        self._hits: Dict[str, list] = {}
        self._lock = threading.Lock()

    def allow(self, key: str) -> bool:
        now = time.monotonic()
        cutoff = now - self._window
        with self._lock:
            hits = [h for h in self._hits.get(key, []) if h > cutoff]
            if len(hits) >= self._limit:
                self._hits[key] = hits
                return False
            hits.append(now)
            self._hits[key] = hits
            # Bound memory: drop keys whose window has fully expired.
            if len(self._hits) > 4096:
                for k in [k for k, v in self._hits.items() if not v or v[-1] <= cutoff]:
                    self._hits.pop(k, None)
            return True


_auth_cache = TtlCache(AUTH_CACHE_SECONDS)
_login_limiter = SlidingWindowRateLimiter(limit=10, window_seconds=60)
_device_failure_limiter = SlidingWindowRateLimiter(limit=5, window_seconds=300)


# --- CONNECTION POOL ---
# Thread-safe connection pool for PyMySQL

class ConnectionPool:
    """Thread-safe connection pool for PyMySQL connections."""
    
    def __init__(self, db_config: dict, pool_size: int = 5):
        self.db_config = db_config
        self.pool_size = pool_size
        self._pool = queue.Queue(maxsize=pool_size)
        self._lock = threading.Lock()
        self._created = 0
        
        # Pre-populate pool
        for _ in range(pool_size):
            try:
                conn = pymysql.connect(**db_config)
                self._pool.put_nowait(conn)
                self._created += 1
            except Exception as e:
                print(f"Warning: Failed to create initial connection: {e}")
    
    def get_connection(self):
        """Get a connection from the pool."""
        try:
            conn = self._pool.get(timeout=5)
            # Validate connection
            try:
                conn.ping(reconnect=True)
                return conn
            except Exception:
                try:
                    conn.close()
                except:
                    pass
                return self._create_connection()
        except queue.Empty:
            return self._create_connection()
    
    def _create_connection(self):
        """Create a new connection outside the pool."""
        with self._lock:
            if self._created < self.pool_size * 2:
                try:
                    conn = pymysql.connect(**self.db_config)
                    self._created += 1
                    return conn
                except Exception:
                    logger.exception("Failed to create a database connection")
                    raise HTTPException(status_code=503, detail="Database unavailable")
        # Pool exhausted, wait for available connection
        try:
            return self._pool.get(timeout=30)
        except queue.Empty:
            raise HTTPException(status_code=503, detail="Connection pool exhausted")
    
    def return_connection(self, conn):
        """Return a connection to the pool."""
        if conn is None:
            return
        try:
            conn.rollback()
            self._pool.put_nowait(conn)
        except queue.Full:
            try:
                conn.close()
            except:
                pass
            with self._lock:
                self._created = max(0, self._created - 1)
        except Exception:
            try:
                conn.close()
            except:
                pass
    
    def close_all(self):
        """Close all connections in the pool."""
        while not self._pool.empty():
            try:
                conn = self._pool.get_nowait()
                conn.close()
            except:
                pass
        self._created = 0

# Pool instances
_dev_pool = None
_prod_pool = None
_pool_lock = threading.Lock()

def get_pool(db_config):
    """Get or create a connection pool for the given db_config."""
    global _dev_pool, _prod_pool
    with _pool_lock:
        if db_config == DB_CONFIG_DEV:
            if _dev_pool is None:
                _dev_pool = ConnectionPool(db_config)
            return _dev_pool
        elif db_config == DB_CONFIG_PROD:
            if _prod_pool is None:
                _prod_pool = ConnectionPool(db_config)
            return _prod_pool
        return None

def get_db_connection(db_config):
    """Get a database connection from the appropriate pool."""
    pool = get_pool(db_config)
    if pool:
        return pool.get_connection()
    # Fallback for unknown configs
    try:
        return pymysql.connect(**db_config)
    except Exception:
        logger.exception("Failed to connect to the database")
        raise HTTPException(status_code=503, detail="Database unavailable")

def return_db_connection(conn, db_config):
    """Return a connection to its pool."""
    pool = get_pool(db_config)
    if pool:
        pool.return_connection(conn)
    else:
        try:
            conn.close()
        except:
            pass

@contextmanager
def db_connection(db_config):
    """Context manager for database connections from pool."""
    conn = get_db_connection(db_config)
    try:
        yield conn
    finally:
        return_db_connection(conn, db_config)

# Cleanup on shutdown
import atexit


@atexit.register
def cleanup_pools():
    global _dev_pool, _prod_pool
    if _dev_pool:
        _dev_pool.close_all()
    if _prod_pool:
        _prod_pool.close_all()



# --- API SETUP ---

app = FastAPI(docs_url=None, redoc_url=None, openapi_url=None)

# Compress large JSON responses (package lists, exports, etc.)
from fastapi.middleware.gzip import GZipMiddleware

app.add_middleware(GZipMiddleware, minimum_size=1000)


@app.middleware("http")
async def limit_request_size(request: Request, call_next):
    """Reject oversized uploads before the body is read into memory."""
    content_length = request.headers.get("content-length")
    if content_length and content_length.isdigit() and int(content_length) > MAX_REQUEST_BYTES:
        logger.warning("Rejected %s %s: %s bytes", request.method, request.url.path, content_length)
        return JSONResponse(status_code=413, content={"detail": "Request body too large"})
    return await call_next(request)


@app.middleware("http")
async def request_context(request: Request, call_next):
    """Attach a correlation id and log one line per request (path only, no query/body)."""
    request_id = request.headers.get("x-request-id") or uuid.uuid4().hex[:12]
    request.state.request_id = request_id
    _request_id.set(request_id)
    started = time.perf_counter()
    response = await call_next(request)
    elapsed_ms = (time.perf_counter() - started) * 1000
    response.headers["X-Request-ID"] = request_id
    level = logging.WARNING if response.status_code >= 500 else logging.INFO
    logger.log(level, "%s %s -> %s %.0fms request_id=%s",
               request.method, request.url.path, response.status_code, elapsed_ms, request_id)
    return response


@app.exception_handler(Exception)
async def unhandled_exception_handler(request: Request, exc: Exception):
    request_id = getattr(request.state, "request_id", "-")
    logger.exception("Unhandled error on %s %s request_id=%s", request.method, request.url.path, request_id, exc_info=exc)
    return JSONResponse(status_code=500, content={"detail": "Internal server error", "request_id": request_id})

def _ensure_column(cursor, table: str, name: str, definition: str, conn):
    cursor.execute(f"SHOW COLUMNS FROM {table} LIKE %s", (name,))
    if cursor.fetchone() is None:
        cursor.execute(f"ALTER TABLE {table} ADD COLUMN {name} {definition}")
        conn.commit()
        logger.info("Added %s.%s", table, name)


MIGRATIONS_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "migrations")


def run_migrations(conn):
    """Apply versioned SQL files once, tracked in ``schema_version``."""
    with conn.cursor() as cursor:
        cursor.execute(
            "CREATE TABLE IF NOT EXISTS schema_version ("
            "version VARCHAR(255) PRIMARY KEY, "
            "applied_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP)"
        )
        cursor.execute("SELECT version FROM schema_version")
        applied = {row[0] for row in cursor.fetchall()}
    conn.commit()

    if not os.path.isdir(MIGRATIONS_DIR):
        return

    for name in sorted(n for n in os.listdir(MIGRATIONS_DIR) if n.endswith(".sql")):
        if name in applied:
            continue

        with open(os.path.join(MIGRATIONS_DIR, name), encoding="utf-8") as migration:
            lines = [line for line in migration.read().splitlines() if not line.strip().startswith("--")]
        statements = [s.strip() for s in "\n".join(lines).split(";") if s.strip()]

        with conn.cursor() as cursor:
            for statement in statements:
                try:
                    cursor.execute(statement)
                except OperationalError as exc:
                    # 1061 = duplicate key name (index already exists).
                    # 1146 = table does not exist (optional archive table).
                    # DDL auto-commits, so a retry after a partial migration
                    # must be able to skip statements applied previously.
                    if exc.args and exc.args[0] == 1061:
                        logger.info("Index already exists, skipping")
                        continue
                    if exc.args and exc.args[0] == 1146:
                        logger.warning("Table for migration statement is missing, skipping: %s", exc)
                        continue
                    raise
            cursor.execute("INSERT INTO schema_version (version) VALUES (%s)", (name,))
        conn.commit()
        logger.info("Applied migration %s", name)


def clear_expired_sessions(conn):
    """Drop expired session hashes so the users table does not accumulate them."""
    with conn.cursor() as cursor:
        cursor.execute(
            "UPDATE users SET session_token_hash = NULL, session_expires = NULL "
            "WHERE session_expires IS NOT NULL AND session_expires < UTC_TIMESTAMP()"
        )
        cleared = cursor.rowcount
    conn.commit()
    if cleared:
        logger.info("Cleared %s expired session(s)", cleared)


@app.on_event("startup")
def ensure_auth_columns():
    """Best-effort schema setup for delta sync, device login and indexes."""
    for db_config in [DB_CONFIG_DEV, DB_CONFIG_PROD]:
        conn = None
        try:
            conn = get_db_connection(db_config)
            with conn.cursor() as cursor:
                _ensure_column(
                    cursor, "packages", "updated_at",
                    "TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP", conn)
                _ensure_column(cursor, "users", "device_key_hash", "VARCHAR(128) NULL", conn)
                _ensure_column(cursor, "users", "session_token_hash", "VARCHAR(64) NULL", conn)
                _ensure_column(cursor, "users", "session_expires", "DATETIME NULL", conn)
            run_migrations(conn)
            clear_expired_sessions(conn)
        except Exception:
            logger.exception("Schema setup failed for %s", db_config.get("database"))
        finally:
            if conn is not None:
                return_db_connection(conn, db_config)

# --- MODELS ---

def to_camel(string: str) -> str:
    parts = string.split('_')
    return parts[0] + ''.join(word.capitalize() for word in parts[1:])

## --- MAIN MODELS --- 
class UserRequest(BaseModel):
    computername: str
    version: str
    lang: str
    is_dev: Optional[bool] = False
    device_key: Optional[str] = None  # required by the endpoint; kept optional for a clear 400

class DeviceResetRequest(BaseModel):
    computername: str
    is_dev: Optional[bool] = None  # None resets the device in both databases

class HeartbeatRequest(BaseModel):
    id: int
    lastcheckin: Optional[str] = datetime.now()

## --- PACKAGE MODELS ---
class Package(BaseModel):
    id: Optional[int] = None
    packageid: str
    sender_name: Optional[str] = None
    sender_address: Optional[str] = None
    sender_phone: Optional[str] = None
    recipient_name: Optional[str] = None
    recipient_address: Optional[str] = None
    recipient_phone: Optional[str] = None
    weight: Optional[float] = None
    value: Optional[float] = None
    contents: Optional[str] = None
    delivery: bool
    removed: bool
    newpackageid: Optional[str] = None
    packageidmodified: bool = False

class StatusRequest(BaseModel):
    ids: List[str]
    use_archive: Optional[bool] = False
    
class PackageIdUpdateRequest(BaseModel):
    packageid: str
    newpackageid: str
    
class MissingPackagesRequest(BaseModel):
    barcodes: List[str]

class PackageStatus(BaseModel):
    id: Optional[int] = None
    createdbyuser: int
    packageid: str
    createddate: datetime
    status: int
    
    class Config:
        allow_population_by_field_name = True

# --- STANDARDIZED RESPONSE MODELS ---

class BaseResponse(BaseModel):
    """Standard response wrapper"""
    success: bool
    data: Optional[dict] = None
    error: Optional[str] = None
    message: Optional[str] = None

class UserResponse(BaseModel):
    id: Optional[int] = None
    computername: str
    access: int
    comment: str
    lastconnectedversion: str
    lang: str
    lastcheckin: datetime

class HeartbeatResponse(BaseModel):
    success: bool
    message: Optional[str] = "Heartbeat updated"

class PackagesResponse(BaseModel):
    """List of package objects"""
    packages: List[dict]

class PackageStatusesResponse(BaseModel):
    statuses: List[PackageStatus]

class PackageByIdResponse(BaseModel):
    package: Optional[dict] = None

class PackageExistsResponse(BaseModel):
    exists: bool

class UpdateResultResponse(BaseModel):
    updated_rows: int
    status: str = "success"

class InsertResponse(BaseModel):
    status: str = "success"
    message: Optional[str] = None
    inserted: Optional[int] = None

class MissingPackagesListResponse(BaseModel):
    packageid: str
    inpackages: bool
    statuses: Optional[List[PackageStatus]] = None

class BatchPackagesResponse(BaseModel):
    packages: List[dict]

class NameSearchResponse(BaseModel):
    packages: List[dict]

class DateStatusPackagesResponse(BaseModel):
    packages: List[dict]

class UserIdsNamesResponse(BaseModel):
    users: List[Dict[str, str]]

class ExportItemResponse(BaseModel):
    id: int
    filename: str
    datetime: datetime
    content: Optional[str] = None

class RepeatingRecipientsResponse(BaseModel):
    recipients: List[Dict[str, object]]

class MissingPackagesResponse(BaseModel):
    packageid: str
    inpackages: bool
    statuses: Optional[List[PackageStatus]] = None
    
class PackageBatchRequest(BaseModel):
    package_ids: List[str]
    use_archive: bool = False
    
class NameSearchRequest(BaseModel):
    sender_name: str
    use_archive: bool = False
    sender_only: bool = False
    # History only needs the newest shipment per receiver; Search needs all.
    latest_per_recipient: bool = False
    # The package being viewed is not part of its own history. Excluding it
    # before collapsing matters: otherwise the newest row for a receiver can
    # be removed afterwards and the whole receiver disappears.
    exclude_package_id: Optional[str] = None
    
class PackageIdRequest(BaseModel):
    packageid: str
    use_archive: Optional[bool] = False
    
class DateStatusRequest(BaseModel):
    start_date: datetime
    end_date: datetime
    status_code: int
    
class UploadExportRequest(BaseModel):
    filename: str
    content_base64: str
    
class RepeatingRecipientsRequest(BaseModel):
    package_list: List[str]
    max_allowed: int



# --- AUTH HELPERS ---

def sha256_hex(value: str) -> str:
    return hashlib.sha256(value.encode("utf-8")).hexdigest()


def issue_session(cursor, user_id: int):
    """Create a short-lived session token and store only its hash in the DB."""
    token = secrets.token_urlsafe(48)
    expires = datetime.now(timezone.utc).replace(tzinfo=None) + timedelta(seconds=SESSION_TTL_SECONDS)
    cursor.execute(
        "UPDATE users SET session_token_hash = %s, session_expires = %s WHERE id = %s",
        (sha256_hex(token), expires, user_id)
    )
    return token, expires


# --- AUTH DEPENDENCY ---

def verify_api_key(authorization: Optional[str] = Header(None)):
    if not authorization or not authorization.startswith("Bearer "):
        raise HTTPException(
            status_code=401,
            detail="Missing or invalid Authorization header",
            headers={"WWW-Authenticate": "Bearer"},
        )

    credential = authorization[7:].strip()
    if not credential:
        raise HTTPException(status_code=401, detail="Missing bearer token")

    credential_hash = sha256_hex(credential)
    cached = _auth_cache.get(credential_hash)
    if cached is not None:
        return cached

    database_error = False
    for db_config in [DB_CONFIG_DEV, DB_CONFIG_PROD]:
        conn = None
        try:
            conn = get_db_connection(db_config)
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                cursor.execute(
                    "SELECT id FROM users WHERE session_token_hash = %s AND session_expires > UTC_TIMESTAMP()",
                    (credential_hash,)
                )
                session_user = cursor.fetchone()
                if session_user:
                    result = {"user_id": session_user["id"], "db_config": db_config}
                    _auth_cache.set(credential_hash, result)
                    return result
        except HTTPException:
            raise
        except Exception:
            database_error = True
            logger.exception("Authentication lookup failed for database %s", db_config.get("database"))
        finally:
            if conn is not None:
                return_db_connection(conn, db_config)

    if database_error:
        raise HTTPException(status_code=503, detail="Authentication service unavailable")

    raise HTTPException(
        status_code=401,
        detail="Invalid or expired session token",
        headers={"WWW-Authenticate": "Bearer"},
    )


# --- ENDPOINTS ---

# --- MAIN ---

@app.post("/get-user", response_model=dict)
async def get_user(request: Request):
    try:
        body = await request.json()
        user_req = UserRequest(**body)
    except Exception:
        raise HTTPException(status_code=400, detail="Invalid request body")

    if not user_req.device_key:
        # Legacy clients used a long-lived API key. They must update.
        raise HTTPException(
            status_code=400,
            detail="This client version is no longer supported. Please update the application."
        )

    client_ip = request.client.host if request.client else "unknown"
    if not _login_limiter.allow(f"{client_ip}:{user_req.computername}"):
        raise HTTPException(
            status_code=429,
            detail="Too many login attempts. Try again later.",
            headers={"Retry-After": "60"},
        )

    db_config = DB_CONFIG_DEV if user_req.is_dev else DB_CONFIG_PROD
    safe_fields = ["id", "computername", "access", "comment",
                   "lastconnectedversion", "lang", "lastcheckin"]

    with db_connection(db_config) as conn:
        try:
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                cursor.execute(
                    "SELECT id, computername, access, comment, lastconnectedversion, lang, lastcheckin, device_key_hash "
                    "FROM users WHERE computername = %s",
                    (user_req.computername,)
                )
                user = cursor.fetchone()
                now = datetime.now()

                if user:
                    cursor.execute(
                        "UPDATE users SET lastconnectedversion = %s, lang = %s, lastcheckin = %s WHERE id = %s",
                        (user_req.version, user_req.lang, now, user["id"])
                    )
                else:
                    cursor.execute(
                        "INSERT INTO users (computername, access, comment, lastconnectedversion, lastcheckin, lang) "
                        "VALUES (%s, %s, %s, %s, %s, %s)",
                        (user_req.computername, 0, "New", user_req.version, now, user_req.lang)
                    )
                    cursor.execute(
                        "SELECT id, computername, access, comment, lastconnectedversion, lang, lastcheckin, device_key_hash "
                        "FROM users WHERE id = %s",
                        (cursor.lastrowid,)
                    )
                    user = cursor.fetchone()

                supplied_hash = sha256_hex(user_req.device_key)
                known_hash = user.get("device_key_hash")
                if known_hash and not secrets.compare_digest(known_hash, supplied_hash):
                    logger.warning("Device key mismatch for %s from %s", user_req.computername, client_ip)
                    if not _device_failure_limiter.allow(user_req.computername):
                        raise HTTPException(
                            status_code=429,
                            detail="Too many failed device attempts. Try again later.",
                            headers={"Retry-After": "300"},
                        )
                    raise HTTPException(
                        status_code=403,
                        detail="Device is not registered for this computer. Ask the administrator to reset it."
                    )

                if not known_hash:
                    cursor.execute(
                        "UPDATE users SET device_key_hash = %s WHERE id = %s",
                        (supplied_hash, user["id"])
                    )
                    logger.info("Registered device for %s", user_req.computername)

                # Housekeeping: drop expired sessions while we are here.
                cursor.execute(
                    "UPDATE users SET session_token_hash = NULL, session_expires = NULL "
                    "WHERE session_expires IS NOT NULL AND session_expires < UTC_TIMESTAMP()"
                )

                token, expires = issue_session(cursor, user["id"])
                conn.commit()

                user["lang"] = user_req.lang
                result = {key: user.get(key) for key in safe_fields}
                result["session_token"] = token
                result["session_expires"] = expires.isoformat()
                logger.info("Login: %s from %s", user_req.computername, client_ip)
                return result

        except HTTPException:
            conn.rollback()
            raise
        except Exception as e:
            conn.rollback()
            raise server_error(e)


@app.post("/admin/reset-device", response_model=dict)
def reset_device(request: DeviceResetRequest, x_admin_key: Optional[str] = Header(None)):
    """Clear a device/session binding after a PC rename or reinstall.

    Requires the ADMIN_API_KEY environment variable and the X-Admin-Key
    header; the normal user credential cannot reset itself.
    """
    if not ADMIN_API_KEY or not x_admin_key or not secrets.compare_digest(x_admin_key, ADMIN_API_KEY):
        raise HTTPException(status_code=401, detail="Missing or invalid admin key")

    configs = [DB_CONFIG_DEV if request.is_dev else DB_CONFIG_PROD] if request.is_dev is not None \
        else [DB_CONFIG_DEV, DB_CONFIG_PROD]

    reset_rows = 0
    for db_config in configs:
        conn = None
        try:
            conn = get_db_connection(db_config)
            with conn.cursor() as cursor:
                cursor.execute(
                    "UPDATE users SET device_key_hash = NULL, session_token_hash = NULL, session_expires = NULL "
                    "WHERE computername = %s",
                    (request.computername,)
                )
                reset_rows += cursor.rowcount
            conn.commit()
        except Exception as e:
            raise server_error(e)
        finally:
            if conn is not None:
                return_db_connection(conn, db_config)

    _auth_cache.clear()
    logger.info("Reset device/session for %s (%s row(s))", request.computername, reset_rows)
    return {"status": "success", "reset_rows": reset_rows}


@app.post("/heartbeat", response_model=dict)
def heartbeat(request: HeartbeatRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    with db_connection(db_config) as conn:
        try:
            with conn.cursor() as cursor:
                # Use the authenticated user, not a client-supplied id.
                sql = "UPDATE users SET lastcheckin = %s WHERE id = %s"
                cursor.execute(sql, (request.lastcheckin, auth["user_id"]))
                conn.commit()
            return {"status": "success", "message": "Heartbeat updated"}
        except Exception as e:
            raise server_error(e)

# --- PACKAGE PROVIDER ---

_common_package_columns = None
_common_package_columns_lock = threading.Lock()


def collapse_latest_per_recipient(packages: List[dict]) -> List[dict]:
    """Keep only the newest shipment per receiver for the History window.

    History is opened for a sender, and a sender that ships to the same
    receiver many times otherwise floods the client with near-identical rows.
    Receiver identity is address + phone + name (trimmed, case-insensitive).
    Rows without an address and a phone are never merged, since an empty
    receiver would collapse unrelated packages. Each kept row carries
    ``shipment_count`` so the UI can show how many shipments it represents.
    """
    def receiver_key(package: dict):
        address = (package.get("recipient_address") or "").strip().casefold()
        phone = (package.get("recipient_phone") or "").strip()
        name = (package.get("recipient_name") or "").strip().casefold()
        if not address and not phone:
            return None
        return (address, phone, name)

    newest = {}
    counts = {}
    unmerged = []

    for package in packages:
        key = receiver_key(package)
        if key is None:
            unmerged.append(package)
            continue
        counts[key] = counts.get(key, 0) + 1
        current = newest.get(key)
        if current is None or (package.get("id") or 0) > (current.get("id") or 0):
            newest[key] = package

    result = []
    for key, package in newest.items():
        package = dict(package)
        package["shipment_count"] = counts[key]
        result.append(package)

    for package in unmerged:
        package = dict(package)
        package["shipment_count"] = 1
        result.append(package)

    # Newest first, so the row kept for a receiver is the one shown on top.
    result.sort(key=lambda p: p.get("id") or 0, reverse=True)
    return result


def get_common_package_columns(cursor) -> str:
    """Backtick-quoted list of columns present in both package tables.

    `packages` and `packages_archive` have drifted (e.g. `updated_at` was added
    to `packages` for delta sync), so `SELECT * ... UNION SELECT *` fails with
    MySQL error 1222 ("the used SELECT statements have a different number of
    columns"). Deriving the shared columns from the live schema keeps the UNION
    valid even if the two tables differ in either direction.
    """
    global _common_package_columns
    if _common_package_columns is not None:
        return _common_package_columns

    with _common_package_columns_lock:
        if _common_package_columns is not None:
            return _common_package_columns

        def columns_of(table: str):
            cursor.execute(
                "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS "
                "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = %s "
                "ORDER BY ORDINAL_POSITION",
                (table,)
            )
            return [next(iter(row.values())) for row in cursor.fetchall()]

        active_columns = columns_of("packages")
        archive_columns = set(columns_of("packages_archive"))
        shared = [c for c in active_columns if c in archive_columns]
        if not shared:
            raise RuntimeError("packages and packages_archive share no columns")

        _common_package_columns = ", ".join(f"`{c}`" for c in shared)
        return _common_package_columns


@app.get("/packages", response_model=List[dict])
def get_all_packages(auth=Depends(verify_api_key)):
    """Deprecated full download kept for old clients; use /packages/sync."""
    db_config = auth["db_config"]
    with db_connection(db_config) as conn:
        try:
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                cursor.execute("SELECT * FROM packages WHERE removed = 0")
                results = cursor.fetchall()
            return results
        except Exception as e:
            raise server_error(e)


@app.get("/packages/sync")
def sync_packages(
    since: Optional[str] = None,
    cursor: Optional[str] = None,
    limit: int = Query(500, ge=1, le=1000),
    auth=Depends(verify_api_key)
):
    db_config = auth["db_config"]

    cursor_ts = None
    cursor_id = None
    if cursor:
        try:
            decoded = base64.b64decode(cursor).decode("utf-8")
            ts_part, id_part = decoded.split("|", 1)
            cursor_ts = ts_part
            cursor_id = int(id_part)
        except Exception:
            cursor_ts = None
            cursor_id = None

    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as c:
            if since:
                if cursor_ts is not None and cursor_id is not None:
                    where = "(updated_at > %s OR (updated_at = %s AND id > %s))"
                    params = [cursor_ts, cursor_ts, cursor_id]
                else:
                    where = "updated_at > %s"
                    params = [since]
            else:
                if cursor_ts is not None and cursor_id is not None:
                    where = "removed = 0 AND (updated_at > %s OR (updated_at = %s AND id > %s))"
                    params = [cursor_ts, cursor_ts, cursor_id]
                else:
                    where = "removed = 0"
                    params = []

            # Explicit columns: the client only needs these, and updated_at is
            # required for the cursor. Avoids SELECT * as the schema grows.
            sync_columns = (
                "id, packageid, sender_name, sender_address, sender_phone, "
                "recipient_name, recipient_address, recipient_phone, weight, value, "
                "contents, delivery, removed, updated_at"
            )
            sql = f"SELECT {sync_columns} FROM packages WHERE {where} ORDER BY updated_at, id LIMIT %s"
            params.append(limit)
            c.execute(sql, params)
            results = c.fetchall()

            c.execute("SELECT NOW() AS server_now")
            server_now = c.fetchone()["server_now"]

        next_cursor = None
        if len(results) == limit and results:
            last = results[-1]
            last_ts = last["updated_at"]
            if isinstance(last_ts, datetime):
                last_ts = last_ts.strftime("%Y-%m-%d %H:%M:%S")
            next_cursor = base64.b64encode(f"{last_ts}|{last['id']}".encode("utf-8")).decode("ascii")

        return {
            "packages": results,
            "nextCursor": next_cursor,
            "serverTime": server_now.strftime("%Y-%m-%d %H:%M:%S") if isinstance(server_now, datetime) else str(server_now),
        }
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/package-statuses", response_model=List[dict])
def get_package_statuses(request: StatusRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    with db_connection(db_config) as conn:
        try:
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                placeholders = ','.join(['%s'] * len(request.ids))
                base_query = f"SELECT id, packageid, createddate, createdbyuser, status FROM package_status WHERE packageid IN ({placeholders})"
                union_query = ""
                if request.use_archive:
                    union_query = f" UNION SELECT id, packageid, createddate, createdbyuser, status FROM package_status_archive WHERE packageid IN ({placeholders})"
                final_query = f"{base_query} {union_query} ORDER BY id"
                cursor.execute(final_query, request.ids * (2 if request.use_archive else 1))
                results = cursor.fetchall()
            return results
        except Exception as e:
            raise server_error(e)


@app.get("/package-status", response_model=List[dict])
def get_status_by_package(packageid: str, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    with db_connection(db_config) as conn:
        try:
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                sql = """
                    SELECT id, packageid, createddate, createdbyuser, status
                    FROM package_status
                    WHERE packageid = %s
                    UNION
                    SELECT id, packageid, createddate, createdbyuser, status
                    FROM package_status_archive
                    WHERE packageid = %s
                    ORDER BY id
                """
                cursor.execute(sql, (packageid, packageid))
                results = cursor.fetchall()
            return results
        except Exception as e:
            raise server_error(e)


@app.post("/insert-package", response_model=dict)
def insert_package(package: Package, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            sql = """
                INSERT INTO packages (
                    packageid, sender_name, sender_address, sender_phone,
                    recipient_name, recipient_address, recipient_phone,
                    weight, value, contents, delivery, removed
                ) VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)
            """
            cursor.execute(sql, (
                package.packageid,
                package.sender_name,
                package.sender_address,
                package.sender_phone,
                package.recipient_name,
                package.recipient_address,
                package.recipient_phone,
                package.weight,
                package.value,
                package.contents,
                package.delivery,
                package.removed
            ))
            conn.commit()
            return {"status": "success", "message": f"Inserted package {package.packageid}"}
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.get("/package-exists", response_model=dict)
def verify_package_exists(packageid: str, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            sql1 = "SELECT id FROM packages WHERE packageid = %s LIMIT 1"
            cursor.execute(sql1, (packageid,))
            in_new = cursor.fetchone() is not None

            if not in_new:
                sql2 = "SELECT id FROM packages_archive WHERE packageid = %s LIMIT 1"
                cursor.execute(sql2, (packageid,))
                in_archive = cursor.fetchone() is not None
            else:
                in_archive = False

            return { "exists": in_new or in_archive }

    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/update-packageid", response_model=dict)
def update_packageid(request: PackageIdUpdateRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            sql = "UPDATE packages SET packageid = %s WHERE packageid = %s"
            cursor.execute(sql, (request.newpackageid, request.packageid))
            conn.commit()
            return {"updated_rows": cursor.rowcount}
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.put("/update-package", response_model=dict) #not needed?
def update_package(package: Package, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            sql = """
                UPDATE packages SET
                    sender_name = %s,
                    sender_address = %s,
                    sender_phone = %s,
                    recipient_name = %s,
                    recipient_address = %s,
                    recipient_phone = %s,
                    weight = %s,
                    value = %s,
                    contents = %s,
                    delivery = %s,
                    removed = %s
                WHERE id = %s
            """
            cursor.execute(sql, (
                package.sender_name,
                package.sender_address,
                package.sender_phone,
                package.recipient_name,
                package.recipient_address,
                package.recipient_phone,
                package.weight,
                package.value,
                package.contents,
                package.delivery,
                package.removed,
                package.id
            ))
            conn.commit()
            return {"updated_rows": cursor.rowcount}
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/insert-package-statuses", response_model=dict)
def insert_package_statuses(statuses: List[PackageStatus], auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            for status in statuses:
                cursor.execute(
                    "INSERT INTO package_status (createdbyuser, packageid, createddate, status) VALUES (%s, %s, %s, %s)",
                    (status.createdbyuser, status.packageid, status.createddate, status.status)
                )
            conn.commit()
        return {"status": "success", "inserted": len(statuses)}
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/find-missing-packages", response_model=List[MissingPackagesResponse])
def find_missing_packages(request: MissingPackagesRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            # Get all existing package IDs
            cursor.execute("SELECT packageid FROM packages")
            existing = {row["packageid"] for row in cursor.fetchall()}

            results = []

            for barcode in request.barcodes:
                if barcode not in existing:
                    results.append({
                        "packageid": barcode,
                        "inpackages": False
                    })
                else:
                    cursor.execute(
                        "SELECT id, packageid, createddate, createdbyuser, status FROM package_status WHERE packageid = %s",
                        (barcode,)
                    )
                    statuses = cursor.fetchall()
                    results.append({
                        "packageid": barcode,
                        "inpackages": True,
                        "statuses": statuses
                    })

        return results

    except Exception as e:
        print("ERROR:", e)
        traceback.print_exc()
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.post("/packages-by-name", response_model=List[dict])
def get_packages_by_sender(
    request: NameSearchRequest,
    auth=Depends(verify_api_key)
):
    db_config = auth["db_config"]
    conn = None

    try:
        conn = get_db_connection(db_config)

        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            sender_param = f"%{request.sender_name}%"
            params = [sender_param]

            # sender_only=True:
            # Only search sender_name
            if request.sender_only:
                where_clause = "sender_name LIKE %s"

            # sender_only=False:
            # Search sender_name and recipient_name
            else:
                recipient_parts = [
                    part.strip()
                    for part in request.sender_name.split()
                    if part.strip()
                ]

                conditions = ["sender_name LIKE %s"]

                for part in recipient_parts:
                    conditions.append("recipient_name LIKE %s")
                    params.append(f"%{part}%")

                where_clause = "(" + " OR ".join(conditions) + ")"

            columns = get_common_package_columns(cursor)

            if request.use_archive:
                sql = f"""
                    SELECT {columns} FROM packages
                    WHERE {where_clause}

                    UNION

                    SELECT {columns} FROM packages_archive
                    WHERE {where_clause}
                """

                # Same WHERE parameters are needed for both SELECTs
                cursor.execute(sql, params + params)

            else:
                sql = f"""
                    SELECT {columns} FROM packages
                    WHERE {where_clause}
                """

                cursor.execute(sql, params)

            rows = cursor.fetchall()
            if request.exclude_package_id:
                rows = [r for r in rows if r.get("packageid") != request.exclude_package_id]
            if request.latest_per_recipient:
                rows = collapse_latest_per_recipient(rows)
            return rows

    except Exception as e:
        raise server_error(e)

    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.post("/package-by-id", response_model=List[dict])
def get_package_by_id(request: PackageIdRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            columns = get_common_package_columns(cursor)
            if request.use_archive:
                cursor.execute(f"""
                    SELECT {columns} FROM packages WHERE packageid = %s
                    UNION
                    SELECT {columns} FROM packages_archive WHERE packageid = %s
                """, (request.packageid, request.packageid))
            else:
                cursor.execute(f"SELECT {columns} FROM packages WHERE packageid = %s", (request.packageid,))
            
            return cursor.fetchall()
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.get("/server-date", response_model=dict)
def get_server_date(auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            cursor.execute("SELECT NOW(), UTC_TIMESTAMP()")
            result = cursor.fetchone()
            server_time = result[0]
            server_utc = result[1].replace(tzinfo=timezone.utc)
            return {
                "server_time": server_time.isoformat(),
                "server_time_utc": server_utc.isoformat()
            }
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/packages-batch", response_model=List[dict])
def get_packages_batch(request: PackageBatchRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    if not request.package_ids:
        raise HTTPException(status_code=400, detail="Empty package ID list")

    conn = None
    try:
        placeholders = ', '.join(['%s'] * len(request.package_ids))
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            columns = get_common_package_columns(cursor)
            sql = f"SELECT {columns} FROM packages WHERE packageid IN ({placeholders})"
            if request.use_archive:
                sql += f" UNION SELECT {columns} FROM packages_archive WHERE packageid IN ({placeholders})"
                params = request.package_ids * 2
            else:
                params = request.package_ids

            cursor.execute(sql, params)
            results = cursor.fetchall()
            return results
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/packages-by-date-and-status", response_model=List[dict])
def get_packages_by_date_and_status(request: DateStatusRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            cursor.callproc("Packages_between_dates_and_status", (request.start_date, request.end_date, request.status_code))
            result = cursor.fetchall()
        return result
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.get("/user-ids-and-names", response_model=List[dict])
def get_user_ids_and_names(auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            cursor.execute("SELECT id, SUBSTRING_INDEX(`comment`, ' ', 1) AS comment FROM users")
            result = cursor.fetchall()
        return result
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.post("/update-packages", response_model=dict)
def update_packages(packages: List[Package] = Body(...), auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            for pkg in packages:
                final_packageid = pkg.newpackageid.strip().lower() if pkg.packageidmodified and pkg.newpackageid else pkg.packageid

                sql = """
                    UPDATE packages SET
                        packageid = %s,
                        sender_name = %s,
                        sender_address = %s,
                        sender_phone = %s,
                        recipient_name = %s,
                        recipient_address = %s,
                        recipient_phone = %s,
                        weight = %s,
                        value = %s,
                        contents = %s,
                        delivery = %s,
                        removed = %s
                    WHERE id = %s
                """
                cursor.execute(sql, (
                    final_packageid,
                    pkg.sender_name,
                    pkg.sender_address,
                    pkg.sender_phone,
                    pkg.recipient_name,
                    pkg.recipient_address,
                    pkg.recipient_phone,
                    pkg.weight,
                    pkg.value,
                    pkg.contents,
                    pkg.delivery,
                    pkg.removed,
                    pkg.id
                ))

                # Optional: update package_status if `newpackageid` is sent
                if pkg.packageidmodified and pkg.newpackageid != pkg.packageid:
                    cursor.execute(
                        "UPDATE package_status SET packageid = %s WHERE packageid = %s",
                        (pkg.newpackageid, pkg.packageid)
                    )
            conn.commit()
        return {"status": "success", "updated": len(packages)}
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.post("/upload-export", response_model=dict)
def upload_export(data: UploadExportRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            now = datetime.now()
            content_bytes = base64.b64decode(data.content_base64)

            sql = "INSERT INTO exports (filename, datetime, content) VALUES (%s, %s, %s)"
            cursor.execute(sql, (data.filename, now, content_bytes))
            conn.commit()
            return {"status": "success", "id": cursor.lastrowid}
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.get("/uploaded-exports", response_model=List[dict])
def get_uploaded_exports(auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            cursor.execute("""
                SELECT id, filename, `datetime`
                FROM exports
                WHERE datetime >= NOW() - INTERVAL 21 DAY
                ORDER BY datetime DESC
            """)
            results = cursor.fetchall()
        return results
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)
        
@app.get("/export/{export_id}", response_model=dict)
def get_export_content(export_id: int, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    with db_connection(db_config) as conn:
        try:
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                cursor.execute("""
                    SELECT id, filename, `datetime`, content
                    FROM exports
                    WHERE id = %s
                """, (export_id,))
                row = cursor.fetchone()

            if not row:
                raise HTTPException(status_code=404, detail="Export not found")

            encoded = base64.b64encode(row["content"]).decode("ascii")

            return {
                "id": row["id"],
                "filename": row["filename"],
                "datetime": row["datetime"],
                "content": encoded
            }
        except HTTPException:
            raise
        except Exception as e:
            raise server_error(e)

@app.post("/find-repeating-recipients", response_model=List[dict])
def find_repeating_recipients(request: RepeatingRecipientsRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]

    # Convert list → CSV string with NO spaces
    csv_list = ",".join(request.package_list)

    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            cursor.callproc(
                "Find_Repeating_Recipients",
                (csv_list, request.max_allowed)
            )
            result = cursor.fetchall()

        return result

    except Exception as e:
        raise server_error(e)

    finally:
        if conn is not None:
            return_db_connection(conn, db_config)



# --- PRINT ENDPOINTS ---

@app.get("/package-ids-exists", response_model=dict)
def package_id_exists(starting: int = Query(...), ending: int = Query(...), auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    conn = None
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            sql = """
                SELECT COUNT(id)
                FROM packages
                WHERE SUBSTRING(packageid, 3, 9) BETWEEN %s AND %s
                  AND packageid LIKE 'cv%%us'
                LIMIT 1
            """
            cursor.execute(sql, (starting, ending))
            count = cursor.fetchone()[0]
            return {"exists": count > 0}
    except Exception as e:
        raise server_error(e)
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)
        
@app.get("/health", response_model=dict)
async def health_check():
    return {"status": "healthy"}