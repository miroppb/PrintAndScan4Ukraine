import asyncio
import hashlib
import json

import pytest
from fastapi import HTTPException
from starlette.requests import Request

import main


def sha(value: str) -> str:
    return hashlib.sha256(value.encode("utf-8")).hexdigest()


class FakeCursor:
    def __init__(self, conn):
        self.conn = conn
        self._one = None
        self._all = []
        self.lastrowid = 42
        self.rowcount = 0

    def execute(self, sql, params=None):
        self.conn.queries.append((" ".join(sql.split()), params))
        normalized = " ".join(sql.split()).lower()
        self.rowcount = 1
        if "session_token_hash = %s" in normalized and normalized.startswith("select"):
            self._one = self.conn.session_user
        elif normalized.startswith("select id, computername"):
            self._one = self.conn.existing_user
        elif normalized.startswith("insert into users"):
            self._one = None
        else:
            self._one = None
        return 1

    def executemany(self, sql, params):
        self.conn.queries.append((" ".join(sql.split()), list(params)))
        return len(params)

    def fetchone(self):
        return self._one

    def fetchall(self):
        return self._all

    def __enter__(self):
        return self

    def __exit__(self, *args):
        return False


class FakeConn:
    def __init__(self, session_user=None, existing_user=None):
        self.session_user = session_user
        self.existing_user = existing_user
        self.queries = []
        self.commits = 0
        self.rollbacks = 0

    def cursor(self, *args, **kwargs):
        return FakeCursor(self)

    def commit(self):
        self.commits += 1

    def rollback(self):
        self.rollbacks += 1


@pytest.fixture(autouse=True)
def clear_auth_cache():
    main._auth_cache.clear()
    yield
    main._auth_cache.clear()


def install_fake_db(monkeypatch, conn):
    calls = {"connections": 0}

    def fake_get(config):
        calls["connections"] += 1
        return conn

    monkeypatch.setattr(main, "get_db_connection", fake_get)
    monkeypatch.setattr(main, "return_db_connection", lambda c, config: None)
    return calls


def make_request(payload):
    body = json.dumps(payload).encode()
    sent = False

    async def receive():
        nonlocal sent
        if sent:
            return {"type": "http.disconnect"}
        sent = True
        return {"type": "http.request", "body": body, "more_body": False}

    return Request(
        {"type": "http", "method": "POST", "path": "/get-user", "headers": [], "client": ("127.0.0.1", 1234)},
        receive,
    )


def test_verify_api_key_accepts_valid_session(monkeypatch):
    conn = FakeConn(session_user={"id": 5})
    install_fake_db(monkeypatch, conn)

    result = main.verify_api_key("Bearer good-token")

    assert result == {"user_id": 5, "db_config": main.DB_CONFIG_DEV}


def test_verify_api_key_rejects_legacy_api_key(monkeypatch):
    conn = FakeConn(session_user=None)
    install_fake_db(monkeypatch, conn)

    with pytest.raises(HTTPException) as exc:
        main.verify_api_key("Bearer old-api-key")

    assert exc.value.status_code == 401
    # The legacy api_key lookup must be gone.
    assert all("FROM users WHERE api_key" not in q for q, _ in conn.queries)


def test_verify_api_key_requires_header():
    with pytest.raises(HTTPException) as exc:
        main.verify_api_key(None)
    assert exc.value.status_code == 401


def test_auth_cache_avoids_second_database_lookup(monkeypatch):
    conn = FakeConn(session_user={"id": 5})
    calls = install_fake_db(monkeypatch, conn)

    main.verify_api_key("Bearer cached-token")
    main.verify_api_key("Bearer cached-token")

    assert calls["connections"] == 1


def test_get_user_requires_device_key(monkeypatch):
    install_fake_db(monkeypatch, FakeConn(existing_user=None))

    with pytest.raises(HTTPException) as exc:
        asyncio.run(main.get_user(make_request({
            "computername": "PC1", "version": "1.8.2.8", "lang": "en", "is_dev": True
        })))

    assert exc.value.status_code == 400
    assert "update" in exc.value.detail.lower()


def test_get_user_registers_device_and_returns_only_session(monkeypatch):
    user = {
        "id": 7, "computername": "PC1", "access": 0, "comment": "New",
        "lastconnectedversion": "1.8.2.8", "lang": "en", "lastcheckin": None,
        "device_key_hash": None,
    }
    conn = FakeConn(existing_user=user)
    install_fake_db(monkeypatch, conn)

    result = asyncio.run(main.get_user(make_request({
        "computername": "PC1", "version": "1.8.2.8", "lang": "en", "is_dev": True,
        "device_key": "device-secret",
    })))

    assert "session_token" in result
    assert "session_expires" in result
    assert "api_key" not in result
    assert any("device_key_hash = %s" in q for q, _ in conn.queries)


def test_get_user_rejects_a_different_device(monkeypatch):
    user = {
        "id": 7, "computername": "PC1", "access": 0, "comment": "New",
        "lastconnectedversion": "1.8.2.8", "lang": "en", "lastcheckin": None,
        "device_key_hash": sha("the-right-secret"),
    }
    install_fake_db(monkeypatch, FakeConn(existing_user=user))

    with pytest.raises(HTTPException) as exc:
        asyncio.run(main.get_user(make_request({
            "computername": "PC1", "version": "1.8.2.8", "lang": "en", "is_dev": True,
            "device_key": "a-wrong-secret",
        })))

    assert exc.value.status_code == 403


def test_reset_device_requires_admin_key(monkeypatch):
    monkeypatch.setattr(main, "ADMIN_API_KEY", "admin-secret")
    install_fake_db(monkeypatch, FakeConn())

    with pytest.raises(HTTPException) as exc:
        main.reset_device(main.DeviceResetRequest(computername="PC1"), "wrong")
    assert exc.value.status_code == 401

    result = main.reset_device(main.DeviceResetRequest(computername="PC1"), "admin-secret")
    assert result["status"] == "success"


def test_rate_limiter_blocks_after_limit():
    limiter = main.SlidingWindowRateLimiter(limit=2, window_seconds=60)
    assert limiter.allow("k")
    assert limiter.allow("k")
    assert not limiter.allow("k")
    assert limiter.allow("other")


def test_collapse_latest_per_recipient_keeps_newest():
    rows = [
        {"id": 1, "recipient_address": "A", "recipient_phone": "1", "recipient_name": "Name"},
        {"id": 3, "recipient_address": "A", "recipient_phone": "1", "recipient_name": "Name"},
        {"id": 2, "recipient_address": None, "recipient_phone": None, "recipient_name": None},
    ]

    result = main.collapse_latest_per_recipient(rows)

    assert [r["id"] for r in result] == [3, 2]
    assert next(r for r in result if r["id"] == 3)["shipment_count"] == 2


def test_server_error_hides_the_exception_message():
    try:
        raise ValueError("password=hunter2")
    except ValueError as e:
        error = main.server_error(e)

    assert error.status_code == 500
    assert error.detail == "Internal server error"
