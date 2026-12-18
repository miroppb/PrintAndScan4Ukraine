# Print And Scan 4 Ukraine

WPF/MVVM desktop app for tracking humanitarian packages shipped to Ukraine — sender, recipient, contents, weight, value, statuses, printing labels, scanning, exports, and reports.

The client talks to a FastAPI server whose base URL is configured in `appsettings.json` (`main.py`). The app no longer connects directly to MySQL. The real hostname is intentionally not documented here.

<img src="https://github.com/miroppb/PrintAndScan4Ukraine/blob/master/PrintAndScan4Ukraine/Images/ScanWindow.png?raw=true" alt="Scan window" width="700"/>

## Current version

**1.8.2.6** — device-bound login with short-lived session keys. See `CHANGE.md` for the full history.

## Requirements

### Client

- Windows 10/11 x64
- The published app is self-contained, so no .NET runtime is required on client PCs
- To build: .NET 10 SDK and Visual Studio 2026 (or `dotnet` CLI)
- Build dependency: `..\..\libmiroppb\libmiroppb\bin\Release\net8.0\libmiroppb.dll` from the sibling `libmiroppb` repository

### Server

- Ubuntu with Python 3, FastAPI, Uvicorn, PyMySQL, python-dotenv
- MariaDB/MySQL databases for DEV and PROD
- Reverse proxy terminating TLS at your configured API hostname

Install server dependencies with:

```bash
pip install -r requirements.txt
```

## Solution layout

| Project | Purpose |
|---|---|
| `PrintAndScan4Ukraine/` | WPF app (`net10.0-windows7.0`) |
| `PrintAndScan4UkraineTests/` | MSTest + Moq unit tests (all offline; no live API calls) |
| `main.py` | FastAPI server |
| `installation_project.ifp` | InstallForge project for the Windows installer |

The `Time` and old `PAS4U` installer projects were removed.

## Client configuration

All client configuration lives in `appsettings.json`, which ships with the app:

```json
{
  "Language": "en",
  "ApiBaseUrl": "https://api.example.invalid",
  "UpdateUrl": "https://updates.example.invalid/PrintAndScan4Ukraine/update.xml",
  "LogHostName": "logs.example.invalid",
  "LogPort": 10015
}
```

The committed values are placeholders. Replace them on each deployment, or override them per machine in `%AppData%\PrintAndScan4Ukraine\appsettings.json` (user settings such as the saved language live in the same file there). The user-level file is merged over the installed defaults, so you do not need to repeat values you are not changing.

The package cache and DPAPI-protected auth material are also stored under `%AppData%\PrintAndScan4Ukraine`.

## Authentication (v1.8.2)

The old flow — “send a computer name, get an API key back” — is no longer used by new clients.

1. On first run the app generates a random device secret and stores it DPAPI-protected under `C:\ProgramData\PrintAndScan4Ukraine\device.key` (machine scope). If ProgramData is not writable, it falls back to `%AppData%\PrintAndScan4Ukraine` with user scope.
2. `/get-user` receives the computer name, version, language, and `device_key`.
3. The server registers the machine (with `access = 0` if new) and returns a short-lived session token. It never returns the long-lived `api_key`.
4. The token is cached in a DPAPI-protected `session.dat` and used as `Authorization: Bearer ...` on all API calls.
5. Tokens are refreshed silently:
   - before they expire (5-minute buffer),
   - after a `401` (with one automatic retry),
   - on resume from sleep/hibernate or Windows unlock.

Session lifetime defaults to 8 hours and can be changed with `SESSION_TTL_SECONDS` on the server.

### Admin workflow

When a new PC first starts, a `users` row appears with `access = 0`. Set the access bitmask on that row:

| Value | Flag |
|---:|---|
| 0 | None |
| 1 | SeePackages |
| 2 | EditSender |
| 4 | EditRecipient (`EditReceipient` in code) |
| 8 | SeeSender |
| 16 | AddNew |
| 32 | Ship |
| 64 | Arrive |
| 128 | Deliver |
| 256 | Export |
| 512 | Print |
| 1024 | EditPackageID |

Combine values with bitwise OR, e.g. `32 + 64 = 96` for Ship + Arrive.

No API key needs to be generated or distributed for v1.8.2 clients.

To re-enroll a PC (rebuild, PC rename, lost secret, or suspected compromise), use the admin endpoint:

```bash
curl -X POST https://<api-host>/admin/reset-device \
  -H "Content-Type: application/json" \
  -H "X-Admin-Key: $ADMIN_API_KEY" \
  -d '{"computername":"PC-NAME"}'
```

Add `"is_dev": true` to reset only the DEV database; without it both DEV and PROD are checked. The next client login re-registers the device. The equivalent SQL, if you have database access:

```sql
UPDATE users
SET device_key_hash = NULL, session_token_hash = NULL, session_expires = NULL
WHERE computername = 'PC-NAME';
```

### Backwards compatibility

There is no legacy auth path anymore. Clients without a `device_key` get a `400` from `/get-user` asking them to update, and `verify_api_key` only accepts short-lived session tokens. A client and server must both be on the device-session flow.

The `users.api_key` column is no longer read or written. After confirming no rollback is needed, it can be dropped manually:

```sql
ALTER TABLE users DROP COLUMN api_key;
```

## Server setup

`.env` (not committed) contains:

```text
ADMIN_API_KEY=
DB_DEV_HOST=
DB_DEV_USER=
DB_DEV_PASSWORD=
DB_DEV_DATABASE=
DB_DEV_PORT=3306
DB_PROD_HOST=
DB_PROD_USER=
DB_PROD_PASSWORD=
DB_PROD_DATABASE=
DB_PROD_PORT=3306
SESSION_TTL_SECONDS=28800
AUTH_CACHE_SECONDS=15
MAX_REQUEST_BYTES=33554432
```

Run with Uvicorn behind the reverse proxy, for example:

```bash
uvicorn main:app --host 127.0.0.1 --port 8091
```

On startup the server best-effort adds missing columns and then applies versioned SQL migrations from `migrations/` (tracked in the `schema_version` table):

- `users.device_key_hash`, `users.session_token_hash`, `users.session_expires`
- `packages.updated_at` for delta sync
- Indexes for auth lookups, delta sync, package/status joins, and export history

No manual migration is normally needed. If the DB user cannot run `ALTER TABLE`/`CREATE INDEX`, startup logs the failure and you must apply the statements manually. Expired session hashes are cleared at startup and during login.

## Server deployment

The production layout is `/home/pas4u.miroppb.com/apps/fastapi-server`, run by the `fastapi` user on port `8091` behind CyberPanel's LiteSpeed (LSWS).

Reference files are in `deploy/`:

| File | Purpose |
|---|---|
| `fastapi-server.service` | systemd unit (one uvicorn worker) |
| `litespeed-vhost.conf` | LiteSpeed/CyberPanel proxy context example |
| `backup.sh` | nightly `mysqldump` of DEV + PROD with rotation |

First-time setup:

```bash
cd /home/pas4u.miroppb.com/apps/fastapi-server

python3 -m venv venv
source venv/bin/activate
pip install --upgrade pip
pip install -r requirements.txt
# If pip cannot use requirements.txt:
# pip install fastapi "uvicorn[standard]" pymysql python-dotenv
deactivate

nano .env
chmod 600 .env
sudo chown -R fastapi:fastapi /home/pas4u.miroppb.com/apps/fastapi-server
sudo chmod 600 /home/pas4u.miroppb.com/apps/fastapi-server/.env

sudo cp deploy/fastapi-server.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now fastapi-server
sudo systemctl status fastapi-server
```

CyberPanel handles the site and TLS certificate. Add the proxy context from `deploy/litespeed-vhost.conf` to the API vhost configuration (usually `/usr/local/lsws/conf/vhosts/<vhost>/vhconf.conf`) and graceful-restart LiteSpeed. If export uploads exceed the default body limit, raise the server-level `maxReqBodySize` in `/usr/local/lsws/conf/httpd_config.conf`.

Deploying an update:

1. Copy `main.py` **and the `migrations/` directory** to `/home/pas4u.miroppb.com/apps/fastapi-server/` (FTP is fine).
2. `sudo systemctl restart fastapi-server`.

`migrations/` must sit next to `main.py`; if it is missing, startup logs that migrations were skipped and continues. Remove the now-unused `DEV_API_KEY` from the server `.env` and add `ADMIN_API_KEY` if you have not already.

Keep `--workers 1`: the login rate limiter and auth cache are in-process. Scale out only after moving them to a shared store such as Redis.

For logs and privacy:

- The API logs one line per request with method, path, status, duration and a `request_id`; it never logs bodies, query strings, names, addresses or phone numbers.
- Server logs go to journald. Cap them there, e.g. `SystemMaxUse=500M` in `/etc/systemd/journald.conf`, or `journalctl --vacuum-time=30d`.
- Client logs are uploaded to the configured Loki host. Retention is a Loki/server setting; keep PII out of log messages rather than relying on deletion.
- `/health` is available for uptime monitoring. Search journald for `request_id=` when a user reports a 5xx.

## Build, test, publish

```bash
# restore/build and run the offline unit tests
dotnet test PrintAndScan4UkraineTests/PrintAndScan4UkraineTests.csproj

# server tests and lint (from the repository root)
pip install -r requirements-dev.txt
pytest
ruff check main.py tests

# publish a self-contained, compressed single-file x64 app
dotnet publish PrintAndScan4Ukraine/PrintAndScan4Ukraine.csproj -p:PublishProfile=win-x64
```

The publish profile writes to `PrintAndScan4Ukraine/bin/Release/net10.0-windows7.0/win-x64/publish/`.

Build the installer with InstallForge (or its CLI):

```powershell
& "C:\Program Files (x86)\solicus\InstallForge\bin\ifbuildx86.exe" `
  -i installation_project.ifp `
  -o .\PrintAndScan4Ukraine\bin\PAS4U-Setup-1.8.2.6.exe
```

The installer places files under `<ProgramFilesX64>\<Company>\<AppName>\` and creates Desktop and Start Menu shortcuts. The app writes settings, cache, and protected auth material outside the install directory, so it does not need write access to Program Files.

## Deploying an update

1. Deploy the updated `main.py` and `migrations/` to Ubuntu and restart the API.
2. Publish the 1.8.2.6 client and build the installer.
3. Update your AutoUpdater.NET `update.xml` URL to version `1.8.2.6`.

AutoUpdater.NET uses that file; the version in `installation_project.ifp` is independent of it. Keep both at the same version.
