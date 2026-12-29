#!/bin/bash
# The role of the MCP server. Runs by itself for a new database. For a database that already exists,
# run it once by hand, before the migration that gives the role its rights:
#   docker compose --profile infra exec postgres bash /docker-entrypoint-initdb.d/02-mcp-role.sh
# Safe to run again: it then only sets the password.
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<-EOSQL
    SELECT 'CREATE ROLE mcp_app' WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'mcp_app') \gexec
    ALTER ROLE mcp_app LOGIN PASSWORD '${MCP_APP_PASSWORD}' NOBYPASSRLS;

    GRANT CONNECT ON DATABASE ${POSTGRES_DB} TO mcp_app;
    GRANT USAGE ON SCHEMA public TO mcp_app;
    -- Nothing else: unlike app_user it gets no rights on new tables. Each one is granted by a migration.
EOSQL