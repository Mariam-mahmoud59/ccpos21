# Super Admin API

Minimal, production-grade API for the Super Admin Dashboard. Uses Supabase as the single source of truth.

## Architecture

This API exists **only** for privileged operations that cannot be done safely from the browser:

- Cross-tenant reads (listing all businesses)
- Privileged mutations (suspend/activate tenants)
- Privileged analytics (aggregate KPIs)
- Audit logging (immutable server-side trail)

## Setup

### 1. Run Supabase Migration

Execute `supabase_admin_migration.sql` in your Supabase SQL Editor to create:
- `super_admins` - Authorized admin users
- `admin_audit_logs` - Immutable audit trail
- `admin_settings` - Global settings

### 2. Add Your Super Admin

Edit the migration or run:
```sql
INSERT INTO super_admins (email, is_active)
VALUES ('your-email@example.com', true);
```

### 3. Configure Environment

```bash
cp .env.example .env
# Edit .env with your Supabase credentials
```

Required environment variables:
- `SUPABASE_URL` - Your Supabase project URL
- `SUPABASE_SERVICE_ROLE_KEY` - Service role key (never expose publicly!)

### 4. Install & Run

```bash
npm install
npm run dev  # Development with auto-reload
npm start    # Production
```

## API Endpoints

| Endpoint | Method | Description |
|----------|--------|-------------|
| `/health` | GET | Liveness check |
| `/ready` | GET | Readiness check (verifies Supabase) |
| `/admin/me` | GET | Current admin profile |
| `/admin/overview` | GET | Global KPIs |
| `/admin/tenants` | GET | List all tenants |
| `/admin/tenants/:id` | GET | Tenant detail |
| `/admin/tenants/:id/suspend` | POST | Suspend tenant |
| `/admin/tenants/:id/activate` | POST | Activate tenant |
| `/admin/audit-logs` | GET | View audit logs |
| `/admin/settings` | GET | Get global settings |
| `/admin/settings` | PUT | Update a setting |

## Authentication

All `/admin/*` endpoints require:
1. Valid Supabase Auth JWT in `Authorization: Bearer <token>` header
2. User email must exist in `super_admins` table with `is_active = true`

## Security

- ✅ Service Role key is server-only
- ✅ All mutations are audit logged
- ✅ Rate limiting enabled (100 req/min default)
- ✅ CORS restricted to configured origins
- ✅ Helmet security headers
