#!/bin/bash
# Runs once, on first database creation. Creates the 3 roles from 08-security-and-tenancy.md §3.
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<-EOSQL
    -- pgvector needs a superuser to install; done here so migrations don't need superuser rights
    CREATE EXTENSION IF NOT EXISTS vector;

    -- 1. migrator: owns the schema, runs EF Core migrations, never used by the running app
    CREATE ROLE migrator LOGIN PASSWORD '${MIGRATOR_PASSWORD}';
    ALTER DATABASE ${POSTGRES_DB} OWNER TO migrator;

    -- 2. app_user: used by API + Worker; can read/write data, cannot change tables, cannot bypass RLS
    CREATE ROLE app_user LOGIN PASSWORD '${APP_USER_PASSWORD}' NOBYPASSRLS;

    -- 3. reporting_ro: read-only, for the cross-tenant /platform dashboard (views granted later)
    CREATE ROLE reporting_ro LOGIN PASSWORD '${REPORTING_PASSWORD}' NOBYPASSRLS;

    GRANT CONNECT ON DATABASE ${POSTGRES_DB} TO app_user, reporting_ro;
    GRANT USAGE ON SCHEMA public TO app_user, reporting_ro;

    -- Every table/sequence the migrator creates in the future is automatically usable by app_user
    ALTER DEFAULT PRIVILEGES FOR ROLE migrator IN SCHEMA public
        GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO app_user;
    ALTER DEFAULT PRIVILEGES FOR ROLE migrator IN SCHEMA public
        GRANT USAGE, SELECT ON SEQUENCES TO app_user;
EOSQL