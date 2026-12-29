-- LOCAL DEVELOPMENT ONLY: two demo tenants with one admin, one user and one reviewer each.
-- Every user's password is: LocalDemo-2026   (hash made by the app's own PasswordHasher)
-- Safe to run again: existing rows are left alone.
-- Run: Get-Content deploy/postgres/seed/dev-seed.sql | docker compose exec -T postgres psql -U postgres -d tenantrag

BEGIN;

INSERT INTO tenants (id, name, slug, monthly_budget_usd, created_at) VALUES
    ('0193f000-0000-7000-8000-00000000a001', 'Northwind Real Estate', 'northwind', 10.00, now()),
    ('0193f000-0000-7000-8000-00000000b001', 'Contoso Finance',       'contoso',   10.00, now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO users (id, tenant_id, email, password_hash, display_name, role, failed_login_count, lockout_until, created_at) VALUES
    ('0193f000-0000-7000-8000-00000000a101', '0193f000-0000-7000-8000-00000000a001', 'admin@northwind.demo',
     'AQAAAAIAAYagAAAAEDnmgm7QGRPgqj8muvC6hGwC80Rr5/XFRuyH9A/c4dfOy7IlD+tCP1Lh7/N38XQosw==', 'Nadia (Northwind admin)', 'TenantAdmin', 0, NULL, now()),
    ('0193f000-0000-7000-8000-00000000a102', '0193f000-0000-7000-8000-00000000a001', 'user@northwind.demo',
     'AQAAAAIAAYagAAAAEDnmgm7QGRPgqj8muvC6hGwC80Rr5/XFRuyH9A/c4dfOy7IlD+tCP1Lh7/N38XQosw==', 'Noah (Northwind user)',   'TenantUser',  0, NULL, now()),
    ('0193f000-0000-7000-8000-00000000a103', '0193f000-0000-7000-8000-00000000a001', 'reviewer@northwind.demo',
     'AQAAAAIAAYagAAAAEDnmgm7QGRPgqj8muvC6hGwC80Rr5/XFRuyH9A/c4dfOy7IlD+tCP1Lh7/N38XQosw==', 'Rosa (Northwind reviewer)', 'TenantReviewer', 0, NULL, now()),
    ('0193f000-0000-7000-8000-00000000b101', '0193f000-0000-7000-8000-00000000b001', 'admin@contoso.demo',
     'AQAAAAIAAYagAAAAEDnmgm7QGRPgqj8muvC6hGwC80Rr5/XFRuyH9A/c4dfOy7IlD+tCP1Lh7/N38XQosw==', 'Clara (Contoso admin)',   'TenantAdmin', 0, NULL, now()),
    ('0193f000-0000-7000-8000-00000000b102', '0193f000-0000-7000-8000-00000000b001', 'user@contoso.demo',
     'AQAAAAIAAYagAAAAEDnmgm7QGRPgqj8muvC6hGwC80Rr5/XFRuyH9A/c4dfOy7IlD+tCP1Lh7/N38XQosw==', 'Carlos (Contoso user)',   'TenantUser',  0, NULL, now()),
    ('0193f000-0000-7000-8000-00000000b103', '0193f000-0000-7000-8000-00000000b001', 'reviewer@contoso.demo',
     'AQAAAAIAAYagAAAAEDnmgm7QGRPgqj8muvC6hGwC80Rr5/XFRuyH9A/c4dfOy7IlD+tCP1Lh7/N38XQosw==', 'Rafael (Contoso reviewer)', 'TenantReviewer', 0, NULL, now())
ON CONFLICT (id) DO NOTHING;

COMMIT;

SELECT t.slug, u.email, u.role FROM users u JOIN tenants t ON t.id = u.tenant_id ORDER BY t.slug, u.role;