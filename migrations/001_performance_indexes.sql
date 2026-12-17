-- Phase 3 performance indexes.
-- Plain CREATE INDEX statements: the migration runner ignores MariaDB/MySQL
-- error 1061 (duplicate index name) so a partially applied migration can be
-- retried safely after a failure.

-- Authentication: a bearer token lookup on every request.
CREATE INDEX ix_users_session_token_hash ON users (session_token_hash);
CREATE INDEX ix_users_session_expires ON users (session_expires);
CREATE INDEX ix_users_computername ON users (computername(64));

-- Delta sync: ordered by updated_at, id.
CREATE INDEX ix_packages_updated_at_id ON packages (updated_at, id);

-- Package lookups and joins.
CREATE INDEX ix_packages_packageid ON packages (packageid(64));
CREATE INDEX ix_packages_archive_packageid ON packages_archive (packageid(64));
CREATE INDEX ix_package_status_packageid_createddate ON package_status (packageid(64), createddate);
CREATE INDEX ix_package_status_archive_packageid ON package_status_archive (packageid(64));

-- Export history.
CREATE INDEX ix_exports_datetime ON exports (`datetime`);
