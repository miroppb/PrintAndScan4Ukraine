# Improvement Plan

Last updated: 2026-12-09
Current version: 1.8.2.12

This plan keeps the current stack: WPF + MVVM on the client, FastAPI + MariaDB on the server. Phases are ordered by risk and value, and each one can ship independently.

## Status

| Phase | Focus | Status |
|---|---|---|
| Phase 0 | Security and data-loss hotfixes | Done |
| Phase 0.2 | Device-bound login, short-lived sessions | Done; legacy API-key path kept for migration |
| Phase 1 | Correctness and UX fixes | Done |
| Phase 2 | MVVM and architecture hardening | Done |
| Phase 3 | API and data-layer hardening | In progress |
| Phase 4 | Build, release, and deployment | Planned |
| Phase 5 | Quality, observability, and UX debt | Planned |

Completed work is in commits `163b384` (auth + Phase 0/1) and `290b313` (v1.8.2.1 fixes).

---

## Phase 2 — MVVM and architecture hardening

Goal: make view models testable and remove UI and network responsibilities from models and data providers, without changing the WPF/MVVM pattern.

Progress: **Phase 2 done** (2.1-2.9).

### 2.1 Composition root and dependency injection

- [x] Add `Microsoft.Extensions.DependencyInjection`.
- [x] Build the container in `App.OnStartup` (remove `StartupUri` and create `MainWindow` from the container).
- [x] Register: `IApiService` (one shared `HttpClient`), `ISessionManager`, `IPackageDataProvider`, `IMainDataProvider`, `IPrintDataProvider`, `IDialogService`, `IFileService`, `IUpdateService`, `IClock`, view models, and windows.
- [x] Remove `new ApiService(...)`, `new APIPackageDataProvider(...)`, `new ScanWindow()`, `new PrintWindow()`, etc. from views and view models.
- [x] Keep a lightweight service locator only for `App.xaml.cs` if needed.

Acceptance: no service construction inside views/view models; tests can construct every view model with fakes.

### 2.2 Dialog and notification service

- [x] Add `IDialogService` (`ShowMessage`, `Confirm`, `Prompt`, `ShowError`) with a WPF implementation in the views layer.
- [x] Replace `MessageBox.Show` in `APIPackageDataProvider`, `Package` validation, and view models.
- [x] Separate user-facing errors from log-only errors.

Acceptance: `PrintAndScan4Ukraine/Data` and `PrintAndScan4Ukraine/Model` contain no `System.Windows`/`MessageBox` references.

### 2.3 Async commands

- [x] Add `AsyncDelegateCommand` with `IsExecuting`, `CanExecute`, cancellation, and an exception hook.
- [x] Convert remaining `async void` command handlers: `ExecuteSave`, `SaveAll`, `ShowHistory`, `ShowShipWindow`, `ShowAddNewWindow`, `ShowArriveWindow`, `ShowDeliverWindow`, `NewPreviewKeyDownEvent`, `ExecuteGenerateReport`, `ExecuteCompletePrevious`, `ExecuteDoneCommand`.
- [x] Window event handlers (`Loaded`, `Closing`, `PreviewKeyDown`) stay in code-behind, but each must have a top-level `try/catch`.
- [x] Disable buttons while their command runs.

Acceptance: no `async void` command handlers; no unobserved exceptions.

### 2.4 Shared MVVM base

- [x] Add `ObservableObject` with `INotifyPropertyChanged` and `SetProperty`.
- [x] Make `MainViewModel`, `PackagesViewModel`, `SearchViewModel`, `HistoryViewModel`, `EditPreviousShipmentViewModel`, `PrintViewModel`, `FindRepeatingRecipientsViewModel` use it.
- [x] Remove duplicated `RaisePropertyChanged` implementations.

### 2.5 Remove global mutable state

- [x] `MainViewModel._CurrentUser` + `GetUser()`.
- [x] `PackagesViewModel.StaticSelectedPackage`.
- [x] `PackagesViewModel.SearchSelectedPackage`.

Replace with instance state plus a small messenger/navigation service.

Acceptance: no mutable public static state in view models.

### 2.6 Navigation and window service

- [x] Add `IWindowService` for opening Scan, Print, Search, History, Report, Edit Previous Shipment, and the scan/status dialogs.
- [x] Remove `new SomeWindow().ShowDialog()` from view models.
- [x] Keep window-specific code-behind for focus, animations, and keyboard handling.

### 2.7 Separate API DTOs from UI models

- [x] Introduce wire DTOs (`PackageDto`, `StatusDto`, `UserDto`) and map them to UI models.
- [x] Centralize contents parsing (currently duplicated in several provider methods).
- [x] Remove the serialized `Contents` string from the UI model, or make it a read-only projection of `Recipient_Contents`.
- [x] Define one mapping layer for camelCase/snake_case differences.

Acceptance: changing an API field touches one mapping file, not five methods.

### 2.8 Validation service

- [x] Move the network call out of `Package.ValidateNewPackageIdAsync` into a `IPackageIdValidator` service.
- [x] Keep debounce/cancellation, but inject the provider and dialog service.
- [x] Keep `Package` a POCO plus `INotifyDataErrorInfo` (or move errors into the validator).

### 2.9 Threading and cancellation

- [x] All view-model continuations run on the UI thread (`ConfigureAwait(true)`).
- [x] Pass a window-lifetime `CancellationToken` into sync, search, export, and print operations.
- [x] Use `IProgress<T>` for long operations instead of ad-hoc spinners.

Acceptance for Phase 2: no `MessageBox` in Data/Model, no service construction in views/VMs, no `async void` commands, no mutable statics, all view models unit-testable, build and tests green.

---

## Phase 3 — API and data-layer hardening

### 3.1 Finish the auth migration and retire the legacy path

- [x] After all clients run 1.8.2+: stop returning `api_key` from `/get-user` and stop accepting legacy keys in `verify_api_key` (or keep a separate admin path).
- [x] Add a supported device-reset flow (admin endpoint or admin UI) instead of manual SQL.
- [ ] Consider a refresh-token exchange: device secret once, then a rotating refresh token + short access token, so the long-term secret is not sent on every refresh.
- [x] Clear expired sessions (`session_token_hash`, `session_expires`) periodically.
- [x] Remove the unused `DEV_API_KEY` variable.

Acceptance: no long-lived credential leaves the server; device reset is a documented, supported operation.

### 3.2 Abuse protection

- [x] Rate-limit `/get-user` per IP and per computer name (nginx or an app-level limiter).
- [x] Log failed device-hash attempts; alert or lock out after repeated failures.
- [x] Add request-size limits (package lists, export uploads).
- [ ] Review CORS only if the Blazor frontend is deployed.

### 3.3 Error handling

- [x] Remove the bare `except` in `verify_api_key`; log with context.
- [x] Stop returning `str(e)` to clients; return a generic 500 and log the detail server-side.
- [x] Use consistent `401` (missing/invalid token) vs `403` (known token, no permission) semantics.
- [x] Replace `Internal Server Error1/2` with structured errors.

### 3.4 Connection handling

- [x] Use the connection pool for `/export/{id}` instead of a raw unpooled connection.
- [x] Ensure every connection is returned in `finally`; consider a decorator/helper to enforce it.
- [ ] Add a startup health check that fails loudly if a pool cannot connect.

### 3.5 Schema and migrations

- [x] Move startup `ALTER TABLE` calls to versioned migrations (Alembic, or SQL files plus a `schema_version` table).
- [x] Add indexes: `users(computername(64))`, `users(api_key(64))`, `users(session_token_hash)`, `packages(packageid(64))`, `package_status(packageid(64), createddate)`.
- [ ] Normalize package ID columns from `TEXT` to `VARCHAR` with a case-insensitive collation.
- [ ] Document the DEV/PROD schema and backup procedure.

### 3.6 Query and payload performance

- [x] Deprecate `/packages` in favor of `/packages/sync`.
- [x] Select only needed columns instead of `SELECT *` for list endpoints.
- [x] Batch status lookups and exports.
- [ ] Measure `/packages/sync` with realistic data volumes.

### 3.7 Server tests

- [x] Add pytest with a `httpx` test client and a disposable test database (or mocked cursor).
- [ ] Cover: first device enrollment, hash mismatch, session expiry, legacy API key, heartbeat ownership, `/get-user` never leaking a key for device clients, rate limiting.
- [x] Add a lint/type check (ruff, optionally mypy).

Acceptance for Phase 3: legacy auth removed after migration, rate limits active, no unhandled bare excepts, migrations versioned, server tests in CI.

---

## Phase 4 — Build, release, and deployment

### 4.1 Reproducible build

- [ ] Resolve the external `libmiroppb.dll` dependency: publish it as a NuGet package, or vendor it as a proper submodule/package. CI cannot build without it.
- [ ] Make `installation_project.ifp` portable: it currently contains absolute paths (`C:\Users\miro\...`). Generate it from a template or use relative paths/build script.
- [ ] Add a clean build script.

### 4.2 CI

- [ ] GitHub Actions on `windows-latest`: restore, build, test, publish, InstallForge CLI build, upload the setup artifact.
- [ ] Separate `ubuntu-latest` workflow for the FastAPI server (lint/tests).
- [ ] Cache NuGet and pip packages.

### 4.3 Configuration deployment

- [ ] Add a build script that publishes, merges a local (gitignored) `appsettings.local.json` into the published `appsettings.json`, then runs InstallForge.
- [ ] Never ship placeholder URLs.
- [ ] Document the per-machine `%AppData%` override.

### 4.4 Version single-sourcing

- [ ] Move the version into `Directory.Build.props` (or one shared file).
- [ ] Generate the InstallForge version and setup filename from it so the csproj and `.ifp` cannot drift.

### 4.5 Code signing

- [ ] Acquire a code-signing certificate.
- [ ] Sign the app exe, the setup exe, and the uninstaller; timestamp them.
- [ ] Enable InstallForge code signing and document the certificate handling.

### 4.6 Upgrade path

- [ ] The old installer put files under `<InstallPath>\publish`; the new one installs at the root.
- [ ] Clean up old files/shortcuts during upgrade, while preserving `%AppData%` user data.
- [ ] Test upgrade from the last released 1.8.x, and test uninstall/reinstall.

### 4.7 Auto-update under Program Files

- [ ] Verify AutoUpdater can replace the exe when installed under `C:\Program Files` without running elevated.
- [ ] If not, add updater elevation or switch to a per-user install (`%LocalAppData%\Programs`).
- [ ] Test an update from 1.8.2.1 to the next version on a clean PC.

### 4.8 Release checklist

- [ ] Version bumped in the client and installer.
- [ ] `CHANGE.md` updated.
- [ ] Server deployed (or confirmed backward compatible).
- [ ] `update.xml` updated to the same version.
- [ ] Setup built, signed, and smoke-tested on a clean VM.
- [ ] Rollback plan documented.

---

## Phase 5 — Quality, observability, and UX debt

### 5.1 Global exception handling

- [x] Handle `DispatcherUnhandledException`, `AppDomain.UnhandledException`, and `TaskScheduler.UnobservedTaskException`.
- [x] Log the **full exception chain**, including inner exceptions (the recent Scan crash only showed the outer message).
- [x] Show a short user-friendly message and keep the app alive where possible.
- [x] Include app version, user, machine name, and a correlation id in the log entry.

### 5.2 Test coverage

- [x] View-model tests with fakes: save gate, sync failure, export cancel, dirty tracking, selection races, offline cache load.
- [x] Server auth tests (see 3.7).
- [x] Add a fake `IPackageDataProvider`/`IDialogService` shared test double.
- [x] Target critical paths, not a coverage percentage.

### 5.3 Logging and privacy

- [x] Structured logging with levels and correlation ids.
- [x] Keep PII (names, addresses, phones) out of logs.
- [x] Avoid logging full API error bodies if they can contain PII.
- [x] Define log retention and upload behavior.

### 5.4 Offline and outbox behavior

- [x] Today offline mode is read-only. Decide whether to add an outbox queue for edits/status changes with conflict handling.
- [x] If not, make the read-only behavior explicit in the UI.

Decision: keep offline mode read-only for now; the Scan window shows “Offline - changes are not saved”.

### 5.5 Performance

- [x] Virtualize the package list.
- [x] Keep mapping/filtering off the UI thread.
- [x] Avoid redundant full-package serialization.
- [x] Measure startup, initial sync, and search with large data sets.

Startup, initial sync and search now log elapsed time and result counts; the numbers should be reviewed from real production logs.

### 5.6 UX debt

- [x] Address the recurring caret-jumping issues noted across many `CHANGE.md` releases.
- [x] Review focus order, keyboard-only scanning, confirmations, and error text.
- [x] Add a visible busy state for every long operation.

### 5.7 Localization and accessibility

- [x] Complete English/Russian translations for new strings.
- [ ] Check high-DPI scaling and contrast.
- [x] Ensure keyboard navigation and screen-reader labels on the main workflows.

Remaining: high-DPI/contrast needs a visual pass on a real display.

---

## Backlog and decisions needed

- [x] Long-term auth: keep the device secret as the long-term credential. Refresh tokens remain an option if the threat model changes. Legacy API-key code has been removed from the client and server; the unused `users.api_key` column can be dropped manually after a rollback window.
- [x] Install scope: keep the Program Files install for now; revisit if the Phase 4.7 auto-update elevation test fails.
- [x] Offline editing: read-only (no outbox).
- [x] `BarcodeServer/` and `BlazorFrontend/`: removed (not needed for now).
- [x] `main_2.py` and `check_lines.py`: removed.
- [x] Whether to scrub the old test token from git history: not needed; the legacy key is retired and was never in the database.
- [x] Server deployment details: systemd unit, LiteSpeed/CyberPanel vhost example, backup script, log retention and monitoring notes are in `deploy/` and the README.

