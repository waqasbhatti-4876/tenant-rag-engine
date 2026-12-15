-- RLS smoke test. Runs inside a transaction and rolls back: leaves no data behind.
-- Run: Get-Content deploy/postgres/checks/rls-smoke.sql | docker compose exec -T postgres psql -U postgres -d tenantrag
BEGIN;

-- Seed two tenants as the superuser (superusers bypass RLS)
INSERT INTO tenants VALUES
    ('11111111-1111-1111-1111-111111111111', 'Acme',   'acme',   10, now()),
    ('22222222-2222-2222-2222-222222222222', 'Globex', 'globex', 10, now());
INSERT INTO users VALUES
    ('a1111111-1111-1111-1111-111111111111', '11111111-1111-1111-1111-111111111111', 'alice@acme.test', 'h', 'Alice', 'TenantUser', 0, NULL, now()),
    ('b2222222-2222-2222-2222-222222222222', '22222222-2222-2222-2222-222222222222', 'bob@globex.test', 'h', 'Bob',   'TenantUser', 0, NULL, now());

-- From here on, act as the application
SET LOCAL ROLE app_user;

\echo '1) No tenant set -> expect 0'
SELECT count(*) AS visible_users FROM users;

\echo '2) Tenant = Acme -> expect alice only'
SELECT set_config('app.tenant_id', '11111111-1111-1111-1111-111111111111', true);
SELECT email FROM users;

\echo '3) Login lookup works without a tenant -> expect bob'
SELECT u.tenant_id, u.role FROM auth_find_user('  BOB@globex.test ') AS u;

\echo '4) Write into another tenant -> expect ERROR: new row violates row-level security policy'
INSERT INTO users VALUES
    (gen_random_uuid(), '22222222-2222-2222-2222-222222222222', 'evil@x.test', 'h', 'Evil', 'TenantUser', 0, NULL, now());

ROLLBACK;