import os
import threading
import queue
import hashlib
import secrets
from contextlib import contextmanager
from datetime import datetime, timezone, timedelta
import json
import base64
import traceback
import time

from fastapi import FastAPI, HTTPException, Header, Depends, Body, Query, UploadFile, File, Request
from fastapi.exceptions import RequestValidationError
from pydantic import BaseModel, Field
import pymysql
import pymysql.cursors
from dotenv import load_dotenv
from typing import Optional, List, Dict, Any

load_dotenv()

# --- CONFIGURATION ---
#https://generate-random.org/api-key-generator?count=1&length=128&type=mixed-numbers&prefix=

DEV_API_KEY = os.getenv("DEV_API_KEY")
SESSION_TTL_SECONDS = int(os.getenv("SESSION_TTL_SECONDS", 8 * 3600))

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
                except Exception as e:
                    raise HTTPException(status_code=503, detail=f"Database connection error: {str(e)}")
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
    except Exception as e:
        raise HTTPException(status_code=503, detail=f"Database connection error: {str(e)}")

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

def _ensure_column(cursor, table: str, name: str, definition: str, conn):
    cursor.execute(f"SHOW COLUMNS FROM {table} LIKE %s", (name,))
    if cursor.fetchone() is None:
        cursor.execute(f"ALTER TABLE {table} ADD COLUMN {name} {definition}")
        conn.commit()
        print(f"Added {table}.{name}", flush=True)


@app.on_event("startup")
def ensure_auth_columns():
    """Best-effort migration: add the columns used by delta sync and device login."""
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
        except Exception as e:
            print(f"auth/updated_at migration skipped/failed for {db_config.get('database')}: {e}", flush=True)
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
    device_key: Optional[str] = None  # None = legacy client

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
    api_key: Optional[str] = None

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
        raise HTTPException(status_code=401, detail="Missing or invalid Authorization header")

    credential = authorization.replace("Bearer ", "", 1).strip()
    credential_hash = sha256_hex(credential)

    for db_config in [DB_CONFIG_DEV, DB_CONFIG_PROD]:
        conn = None
        try:
            conn = get_db_connection(db_config)
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                # Short-lived session token first.
                cursor.execute(
                    "SELECT id FROM users WHERE session_token_hash = %s AND session_expires > UTC_TIMESTAMP()",
                    (credential_hash,)
                )
                session_user = cursor.fetchone()
                if session_user:
                    return {"user_id": session_user["id"], "db_config": db_config}

                # Legacy long-lived API key.
                cursor.execute("SELECT id FROM users WHERE api_key = %s", (credential,))
                legacy_user = cursor.fetchone()
                if legacy_user:
                    return {"user_id": legacy_user["id"], "db_config": db_config}
        except Exception:
            continue
        finally:
            if conn is not None:
                return_db_connection(conn, db_config)

    raise HTTPException(status_code=403, detail="Invalid or unauthorized API key")


# --- ENDPOINTS ---

# --- MAIN ---

@app.post("/get-user", response_model=dict)
async def get_user(request: Request):
    body = await request.json()

    try:
        user_req = UserRequest(**body)
    except Exception:
        raise HTTPException(status_code=500, detail="Internal Server Error1")

    db_config = DB_CONFIG_DEV if user_req.is_dev else DB_CONFIG_PROD
    safe_fields = ["id", "computername", "access", "comment",
                   "lastconnectedversion", "lang", "lastcheckin"]

    with db_connection(db_config) as conn:
        try:
            cursor = conn.cursor(pymysql.cursors.DictCursor)
            cursor.execute("SELECT * FROM users WHERE computername = %s", (user_req.computername,))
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
                conn.commit()
                cursor.execute("SELECT * FROM users WHERE computername = %s", (user_req.computername,))
                user = cursor.fetchone()

            user["lang"] = user_req.lang

            # --- NEW: device-bound login ---
            if user_req.device_key:
                supplied_hash = sha256_hex(user_req.device_key)
                known_hash = user.get("device_key_hash")
                if known_hash and known_hash != supplied_hash:
                    raise HTTPException(
                        status_code=403,
                        detail="Device is not registered for this computer. Ask the administrator to reset it."
                    )
                if not known_hash:
                    cursor.execute(
                        "UPDATE users SET device_key_hash = %s WHERE id = %s",
                        (supplied_hash, user["id"])
                    )

                token, expires = issue_session(cursor, user["id"])
                conn.commit()

                result = {key: user.get(key) for key in safe_fields}
                result["session_token"] = token
                result["session_expires"] = expires.isoformat()
                return result

            # --- LEGACY: unchanged behaviour for old clients ---
            conn.commit()
            result = {key: user.get(key) for key in safe_fields}
            if user.get("api_key"):
                result["api_key"] = user["api_key"]
            return result

        except HTTPException:
            raise
        except Exception as e:
            raise HTTPException(status_code=500, detail="Internal Server Error2")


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
            raise HTTPException(status_code=500, detail=str(e))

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
    db_config = auth["db_config"]
    with db_connection(db_config) as conn:
        try:
            with conn.cursor(pymysql.cursors.DictCursor) as cursor:
                cursor.execute("SELECT * FROM packages WHERE removed = 0")
                results = cursor.fetchall()
            return results
        except Exception as e:
            raise HTTPException(status_code=500, detail=str(e))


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

            sql = f"SELECT * FROM packages WHERE {where} ORDER BY updated_at, id LIMIT %s"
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
        raise HTTPException(status_code=500, detail=str(e))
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
            raise HTTPException(status_code=500, detail=str(e))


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
            raise HTTPException(status_code=500, detail=str(e))


@app.post("/insert-package", response_model=dict)
def insert_package(package: Package, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.get("/package-exists", response_model=dict)
def verify_package_exists(packageid: str, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/update-packageid", response_model=dict)
def update_packageid(request: PackageIdUpdateRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    try:
        conn = get_db_connection(db_config)
        with conn.cursor() as cursor:
            sql = "UPDATE packages SET packageid = %s WHERE packageid = %s"
            cursor.execute(sql, (request.newpackageid, request.packageid))
            conn.commit()
            return {"updated_rows": cursor.rowcount}
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.put("/update-package", response_model=dict) #not needed?
def update_package(package: Package, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/insert-package-statuses", response_model=dict)
def insert_package_statuses(statuses: List[PackageStatus], auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/find-missing-packages", response_model=List[MissingPackagesResponse])
def find_missing_packages(request: MissingPackagesRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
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
        raise HTTPException(status_code=500, detail=str(e))

    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.post("/package-by-id", response_model=List[dict])
def get_package_by_id(request: PackageIdRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.get("/server-date", response_model=dict)
def get_server_date(auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/packages-batch", response_model=List[dict])
def get_packages_batch(request: PackageBatchRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    if not request.package_ids:
        raise HTTPException(status_code=400, detail="Empty package ID list")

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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.post("/packages-by-date-and-status", response_model=List[dict])
def get_packages_by_date_and_status(request: DateStatusRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            cursor.callproc("Packages_between_dates_and_status", (request.start_date, request.end_date, request.status_code))
            result = cursor.fetchall()
        return result
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)


@app.get("/user-ids-and-names", response_model=List[dict])
def get_user_ids_and_names(auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    try:
        conn = get_db_connection(db_config)
        with conn.cursor(pymysql.cursors.DictCursor) as cursor:
            cursor.execute("SELECT id, SUBSTRING_INDEX(`comment`, ' ', 1) AS comment FROM users")
            result = cursor.fetchall()
        return result
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.post("/upload-export", response_model=dict)
def upload_export(data: UploadExportRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)

@app.get("/uploaded-exports", response_model=List[dict])
def get_uploaded_exports(auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)
        
import base64

@app.get("/export/{export_id}", response_model=dict)
def get_export_content(export_id: int, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
    try:
        conn = pymysql.connect(
            **db_config,
            cursorclass=pymysql.cursors.DictCursor,
            client_flag=pymysql.constants.CLIENT.MULTI_STATEMENTS,
            read_timeout=60,
            write_timeout=60,
            max_allowed_packet=16 * 1024 * 1024
        )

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

    except Exception as e:
        import traceback
        print("ERROR:", e)
        traceback.print_exc()
        raise HTTPException(status_code=500, detail=str(e))

    finally:
        if conn is not None:
            try:
                conn.close()
            except:
                pass
        
@app.post("/find-repeating-recipients", response_model=List[dict])
def find_repeating_recipients(request: RepeatingRecipientsRequest, auth=Depends(verify_api_key)):
    db_config = auth["db_config"]

    # Convert list → CSV string with NO spaces
    csv_list = ",".join(request.package_list)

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
        raise HTTPException(status_code=500, detail=str(e))

    finally:
        if conn is not None:
            return_db_connection(conn, db_config)



# --- PRINT ENDPOINTS ---

@app.get("/package-ids-exists", response_model=dict)
def package_id_exists(starting: int = Query(...), ending: int = Query(...), auth=Depends(verify_api_key)):
    db_config = auth["db_config"]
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
        raise HTTPException(status_code=500, detail=str(e))
    finally:
        if conn is not None:
            return_db_connection(conn, db_config)
        
@app.get("/health", response_model=dict)
async def health_check():
    return {"status": "healthy"}