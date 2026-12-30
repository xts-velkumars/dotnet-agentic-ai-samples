-- Run once per server as an administrator. Set passwords or managed identities your own way.
-- billing_owner owns the tables and runs migrations.
-- billing_app is what the API uses: it owns nothing and cannot bypass row-level security.
CREATE ROLE billing_owner LOGIN NOSUPERUSER NOBYPASSRLS;
CREATE ROLE billing_app   LOGIN NOSUPERUSER NOBYPASSRLS;

GRANT CREATE, USAGE ON SCHEMA public TO billing_owner;
GRANT USAGE ON SCHEMA public TO billing_app;

ALTER DEFAULT PRIVILEGES FOR ROLE billing_owner IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO billing_app;
