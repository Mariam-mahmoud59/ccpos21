# CC_POS — Complete Codebase Audit & Functional Inventory

> Generated: 2026-02-09

This file is the comprehensive "current state" audit requested. It references files in the repository and calls out issues, missing pieces, and an implementation plan. Any secrets discovered during scanning were redacted and flagged; do not store or commit service_role keys in the repo.

---

## 1) EXECUTIVE SUMMARY

What the system currently does end-to-end
- The Desktop POS (`src/POSSystem`) is a WPF (.NET) application that uses a local SQLite DB and a sync queue (`SyncRecord`). The background `CloudSyncService` pushes queued changes to the Supabase REST API (`/rest/v1/<table>`) approximately every 30s. Tenant isolation is enforced by sending `X-Business-Id` and `X-Branch-Id` HTTP headers for Row Level Security (RLS).
- Supabase is the system of record. The repository contains multiple SQL migration files and a desktop-aligned schema with RLS policies and triggers (`src/POSSystem/Database/supabase_schema.sql`, `supabase_migration.sql`, etc.). Desktop pairing also uses a DB function `link_machine_to_owner(p_machine_id TEXT)`.
- The Super Admin Dashboard (React + Vite) uses the frontend Supabase client for tenant-scoped operations and Supabase Auth for login. It uses a thin Admin API for privileged cross-tenant operations.
- The Thin Admin API (`Super-Admin Dashboard Design/admin-api`) is a small Express server that creates a server-side Supabase client with the service_role key and exposes `/admin/*` endpoints (me, overview, tenants, suspend/activate, audit-logs, settings). The API verifies incoming Supabase access tokens by calling `supabaseAdmin.auth.getUser(token)` and then consulting the `super_admins` table.

Biggest blockers / broken flows
- Secrets leakage: committed service role key file found at `Super-Admin Dashboard Design/admin-api/.env` (P0). Also a frontend anon fallback key in `Super-Admin Dashboard Design/src/utils/supabase/info.tsx` (should be env-driven). These must be removed and rotated immediately.
- Developer artifacts: `DevSecret2026` developer license and seeded dev tenant (`de000000-...`) appear in code/migrations; remove for production.
- Presence/Realtime: no explicit presence/heartbeat table exists. Dashboard cannot show accurate online/offline status without a server-side heartbeat derived from DB writes or triggers (see proposed design).

Highest-risk security issues (P0 / P1 / P2)
- P0 (Immediate)
  - Committed `SUPABASE_SERVICE_ROLE_KEY` in `Super-Admin Dashboard Design/admin-api/.env` — full DB privilege if key is leaked. Action: remove and rotate key.
  - Committed frontend anon fallback in `Super-Admin Dashboard Design/src/utils/supabase/info.tsx` — remove and supply `VITE_SUPABASE_ANON_KEY` via build env.
  - Seeded developer key `DevSecret2026` and seeded dev tenant in `supabase_migration.sql` — remove from prod migrations.
- P1 (High)
  - Local deterministic license validation in `src/POSSystem/Services/LicenseManager.cs` is weak and forgable; implement server-side validation.
  - `admin-api` attempted use of `supabaseAdmin.rpc('jsonb_set', ...)` — incorrect RPC usage; fallback exists but fix recommended.
- P2 (Medium)
  - No audit retention policy for `admin_audit_logs`.

---

## 2) PROJECT MAP

Major components
- Desktop POS (WPF/.NET)
  - Path: `src/POSSystem/`
  - Entrypoints: `App.xaml.cs`, `MainWindow.xaml.cs`
  - Key services: `CloudSyncService.cs`, `SqliteDataService.cs`, `LicenseManager.cs`, `TenantContext.cs`.

- Super Admin Dashboard (React/Vite)
  - Path: `Super-Admin Dashboard Design/src/`
  - Supabase client: `src/utils/supabase/client.tsx` and `src/utils/supabase/info.tsx` (fallback — remove)
  - API client: `src/api/adminClient.ts` (calls Admin API endpoints)

- Thin Admin API (Node/Express)
  - Path: `Super-Admin Dashboard Design/admin-api/`
  - Entrypoint: `src/index.js`
  - Routes: `src/routes/admin.js`
  - Middleware: `src/middleware/auth.js`, `requestId.js`, `errorHandler.js`
  - Supabase admin client: `src/lib/supabase.js` (exports `supabaseAdmin`, `verifySupabaseToken`)
  - Audit service: `src/services/audit.js`

- Supabase SQL / migrations
  - Files: `supabase_migration.sql`, `supabase_businesses_fix.sql`, `supabase_rls_fix.sql`, `src/POSSystem/Database/supabase_schema.sql`, `Super-Admin Dashboard Design/admin-api/supabase_admin_migration.sql`, etc.

Dependency graph (calls, auth, tables)
- Desktop -> Supabase REST (HTTP) using configured `Supabase:Url` and `Supabase:ApiKey`. Adds headers: `apikey`, `Authorization: Bearer <key>`, `X-Business-Id`, `X-Branch-Id`.
- Dashboard frontend -> Supabase (anon client) for tenant-scoped operations (auth/sign-in) and Realtime subscriptions.
- Dashboard -> Admin API (`/admin/*`) for privileged cross-tenant operations. Admin API expects `Authorization: Bearer <Supabase access_token>`.
- Admin API -> Supabase (service_role client) for cross-tenant operations and for verifying access tokens via `supabaseAdmin.auth.getUser(token)`.

Common tables accessed
- `businesses` / `business_profiles`, `products`, `transactions`, `transaction_items`, `staff_members`.
- Admin-only: `super_admins`, `admin_audit_logs`, `admin_settings` (present in `supabase_admin_migration.sql`).

---

## 3) FILE-BY-FILE REPORT (MANDATORY)

Note: I include the most relevant files in the requested folders. For UI view XAML files and many smaller helpers, I grouped them. If you want an exhaustive line-by-line file dump for *every* file, I can produce that as a follow-up.

### Desktop (`src/POSSystem/`)

- `src/POSSystem/App.xaml.cs`
  - Purpose: App entry; DI bootstrapping.
  - Exports: `App`.
  - Side effects: Initializes services on startup.
  - Data: reads `appsettings.json`.
  - Prod-ready: Yes.

- `src/POSSystem/MainWindow.xaml(.cs)`
  - Purpose: Main UI.
  - Prod-ready: Yes.

- `src/POSSystem/Services/CloudSyncService.cs`
  - Purpose: Background sync with Supabase REST; uses multi-tenant headers.
  - Exports: `StartSync()`, `StopSync()`, `SyncAsync()`, `CheckConnectionAsync()`.
  - Side effects: HTTP requests to Supabase REST (`products`, `transactions` etc.); writes `sync_log.txt`; updates local `SyncRecord` via `IDataService` methods.
  - Reads/writes: Supabase REST, local SQLite `SyncRecords` table via `SqliteDataService`.
  - Prod-ready: Yes.
  - Issues: Must ensure local config `Supabase:ApiKey` is not a service_role key in shipped builds.

- `src/POSSystem/Data/SqliteDataService.cs`
  - Purpose: Local SQLite DAL; creates `SyncRecord`s for changes; migration helpers.
  - Exports: CRUD for products, transactions; `AddToSyncQueueAsync`, `GetPendingSyncRecordsAsync`, `MarkAsSyncedAsync`.
  - Side effects: Writes/reads local SQLite DB; persists tenant-bound data using `TenantContext` when needed.
  - Prod-ready: Yes.

- `src/POSSystem/Services/LicenseManager.cs`
  - Purpose: Local license handling; developer mode support; deterministic business id extraction from license key.
  - Exports: `ActivateLicenseAsync(string licenseKey)`, `ValidateLicenseAsync()`, `BindToBranchAsync(Guid, string)`, `IsFeatureEnabled(string)`.
  - Side effects: Reads/writes local `.license` file in `%LocalAppData%\POSSystem\.license`; sets `TenantContext` which persists `.tenant` with DPAPI. Uses `DeveloperSecretKey = "DevSecret2026"` and `DeveloperBusinessId` for dev mode.
  - Reads/writes: local filesystem only.
  - Prod-ready: Partial — local deterministic license validation is a security weakness and the dev key must be gated (see recommendations).
  - TODO: Implement server-side license validation; remove hardcoded dev key from prod builds.

- `src/POSSystem/Services/LicenseService.cs`
  - Purpose: Builds machine id from WMI / fallback to GUID; optionally calls external licensing API (`Stripe:ApiEndpoint`).
  - Exports: `GetMachineId()`, `VerifySubscriptionAsync()`.
  - Side effects: Network calls if `Stripe:ApiEndpoint` configured; otherwise returns trial/offline fallback.
  - Prod-ready: Partial — depends on configured license endpoint.

- `src/POSSystem/Services/TenantContext.cs`
  - Purpose: Holds and persists tenant (business + branch + staff) context into an encrypted `.tenant` DPAPI file.
  - Exports: `SetBusinessContext`, `SetBranchContext`, `ClearContext`, `LoadPersistedContext`.
  - Side effects: File writes (DPAPI encrypted) to `%LocalAppData%\POSSystem\.tenant`.
  - Prod-ready: Yes.

- `src/POSSystem/Models/SyncRecord.cs`
  - Purpose: Sync queue model with enums `SyncOperation`, `SyncStatus`.
  - Prod-ready: Yes.

- `src/POSSystem/Views/*`, `src/POSSystem/ViewModels/*` (UI layer)
  - Purpose: UI screens for login, license, settings, dashboard, branch selector, reports.
  - Side effects: Call services above (e.g., `LicenseManager`, data services); write local files via those services.
  - Prod-ready: Yes (UI appears complete).

### Dashboard (frontend) — `Super-Admin Dashboard Design/src/`

- `src/utils/supabase/client.tsx`
  - Purpose: Create frontend Supabase client.
  - Exports: `supabase`, helper functions `getSession`, `signUp`, `signIn`, `signOut`.
  - Side effects: Uses env `VITE_SUPABASE_URL`, `VITE_SUPABASE_ANON_KEY` or fallback to `src/utils/supabase/info.tsx` (fallback must be removed in prod).
  - Prod-ready: Partial — remove committed fallback.

- `src/utils/supabase/info.tsx`
  - Purpose: Autogenerated fallback constants `projectId` and `publicAnonKey`.
  - Note: Contains a committed anon key fallback (not a secret like service_role but should not be committed). Replace with env usage.
  - Prod-ready: No — remove fallback.

- `src/api/adminClient.ts`
  - Purpose: Client library to call thin Admin API. Attaches `Authorization: Bearer <session.access_token>` pulled from `supabase.auth.getSession()`.
  - Exports: `getAdminMe`, `getOverview`, `getTenants`, `getTenantById`, `suspendTenant`, `activateTenant`, `getAuditLogs`, `getSettings`, `updateSetting`, etc.
  - Side effects: Network calls to Admin API (configured via `VITE_ADMIN_API_URL`).
  - Prod-ready: Yes.

- `src/supabase/queries.ts`
  - Purpose: Tenant-scoped data queries (e.g., `getBusinessProfile`, `getProducts`, `getTransactions`), uses `supabase.auth.getUser()` to find owner based `business_profiles`.
  - Exports: multiple data helpers and `subscribeToTransactions()` for realtime transaction inserts.
  - Side effects: Realtime subscriptions via supabase channels.
  - Prod-ready: Yes.

- UI pages/components
  - Purpose: Dashboard UI (KPIs, tenants, details, audit logs, settings).
  - Side effects: Calls `adminClient` and `supabase` queries.
  - Prod-ready: Mostly yes; some components may show placeholder data for empty states.

### Thin Admin API (`Super-Admin Dashboard Design/admin-api/`)

- `src/index.js`
  - Purpose: Express server startup; sets helmet, CORS, rate-limiter, logging, mounts `/admin` routes and health endpoints.
  - Exports: default `app` (for tests).
  - Prod-ready: Yes.

- `src/lib/supabase.js`
  - Purpose: Creates `supabaseAdmin` server client using `SUPABASE_SERVICE_ROLE_KEY`. Provides `verifySupabaseToken(token)` using `supabaseAdmin.auth.getUser(token)`.
  - Exports: `supabaseAdmin`, `verifySupabaseToken`.
  - Side effects: Throws if `SUPABASE_URL` or `SUPABASE_SERVICE_ROLE_KEY` missing.
  - Prod-ready: Yes **but** the service_role key must be kept out of the repo and rotate immediately if leaked.

- `src/middleware/auth.js`
  - Purpose: `requireSuperAdmin` middleware: extracts Bearer token; calls `verifySupabaseToken`; checks `super_admins` table for `is_active`.
  - Exports: `requireSuperAdmin`.
  - Side effects: Updates `super_admins.last_login_at` (fire-and-forget).
  - Prod-ready: Yes.

- `src/routes/admin.js`
  - Purpose: All admin endpoints under `/admin`.
  - Exports: default router.
  - Important handlers:
    - `GET /admin/me` — returns `req.admin` attached by middleware.
    - `GET /admin/overview` — reads `businesses` and `transactions` to compute KPIs.
    - `GET /admin/tenants` — lists `businesses` with branch & transaction counts (reads `branches`, `transactions`).
    - `GET /admin/tenants/:id` — returns tenant details, branches, staff/product counts.
    - `POST /admin/tenants/:id/suspend` — updates `businesses.settings` (attempts `rpc('jsonb_set',...)`, falls back to read+update), logs audit.
    - `POST /admin/tenants/:id/activate` — updates `businesses.settings`, logs audit.
    - `GET /admin/audit-logs` — reads `admin_audit_logs`.
    - `GET /admin/settings` / `PUT /admin/settings` — read/upsert `admin_settings`.
  - Side effects: Writes to `businesses` (settings) and `admin_audit_logs`.
  - Prod-ready: Yes; note `jsonb_set` RPC usage is suspect — fallback code does a safe update.

- `src/services/audit.js`
  - Purpose: `logAuditEvent` inserts into `admin_audit_logs`; `getClientIp` helper.
  - Exports: `logAuditEvent`, `getClientIp`.
  - Side effects: DB insert (audit log). Fire-and-forget with error logging.
  - Prod-ready: Yes.

- `src/middleware/requestId.js`, `src/middleware/errorHandler.js`
  - Purpose: request tracing and safe error responses.
  - Prod-ready: Yes.

- `admin-api/.env` (committed, **P0**) — contains `SUPABASE_SERVICE_ROLE_KEY` and other local vars.
  - Issue: remove this file from repo, add to `.gitignore`, and rotate the key immediately.

### Supabase SQL / migrations

- `src/POSSystem/Database/supabase_schema.sql`
  - Purpose: Desktop-oriented schema (`business_profiles`, `products`, `transactions`, `transaction_items`, `staff_members`) including RLS policies for `authenticated` and `service_role`, triggers, and `link_machine_to_owner(p_machine_id TEXT)` function used for desktop pairing.
  - Side effects: creates tables/triggers/funcs; enables publication for realtime on `products` if missing.
  - Prod-ready: Yes (review RLS `current_setting('request.headers')` usage to ensure alignment with REST header injection).

- `supabase_migration.sql` (top-level)
  - Purpose: migrates to `businesses` tenant table, adds `business_id` columns across tables, creates tenant isolation policies, indexes, and seeds an example dev tenant with license key `DevSecret2026`.
  - Side effects: **contains seeded dev data** — remove for production.

- `Super-Admin Dashboard Design/admin-api/supabase_admin_migration.sql`
  - Purpose: creates `super_admins`, `admin_audit_logs`, `admin_settings` and seeds default `admin_settings`.
  - Side effects: creates admin-only tables; RLS enabled with no policies so only service_role can access.
  - Prod-ready: Yes.

- Other migration files (`supabase_businesses_fix.sql`, `supabase_rls_fix.sql`, etc.)
  - Purpose: housekeeping and fixes. Review before applying.

---

## 4) FUNCTIONALITY INVENTORY (FEATURE LIST)

Auth & authorization
- Supabase frontend auth (sign-in): Implemented ✅ (file: `src/utils/supabase/client.tsx` signIn/signUp)
- Super-admin verification: Implemented ✅ (`admin-api/src/middleware/auth.js` uses `verifySupabaseToken` and `super_admins` table)

Tenant management
- Tenant list: Implemented ✅ (`admin-api/src/routes/admin.js` GET `/admin/tenants` and frontend `src/api/adminClient.ts`)
- Tenant detail: Implemented ✅ (`GET /admin/tenants/:id`)
- Suspend / Activate: Implemented ✅ (`POST /admin/tenants/:id/suspend` and `/activate`) — uses JSONB settings update (fallback safe path exists)
- Create tenant: Partial 🟡 — desktop pairing via `link_machine_to_owner` exists; Admin API lacks an explicit `POST /admin/tenants` creation endpoint.

KPIs / analytics
- Admin KPIs (tenant counts, revenue this month): Implemented ✅ (`GET /admin/overview` in admin API)

Settings + audit logs
- Admin settings (KV): Implemented ✅ (`admin_settings` table + routes GET/PUT)
- Admin audit logs: Implemented ✅ (`admin_audit_logs` and `logAuditEvent`) — no retention configured.

Desktop sync behavior
- Local sync queue + background uploader: Implemented ✅ (`SqliteDataService` + `CloudSyncService`)
- RLS via `X-Business-Id` header: Implemented ✅ (CloudSyncService sets headers; supabase migrations provide tenant isolation policies)
- Realtime subscriptions: Partial 🟡 (frontend subscribes to `transactions` changes; presence not implemented)

Plans & licensing
- `plans` and `business_plans`: Not implemented ❌ (no dedicated tables found)
- License storing (per-business license_key): Partially implemented ✅ (migrations created `license_key` column on `businesses`) but server issuance/validation not implemented
- Desktop license activation: Partial 🟡 (implemented locally in `LicenseManager.cs` using deterministic logic and developer key; no server-side authoritative validation endpoint found)

---

## 5) ENDPOINTS + CONTRACTS

Admin API routes (summary)
- `GET /health` — Public. Returns `{status:'healthy'}`.
- `GET /ready` — Public. Checks Supabase connectivity by querying `businesses`.
- `GET /admin/me` — Auth: `requireSuperAdmin`. Returns `{ userId, email }`.
- `GET /admin/overview` — Auth: `requireSuperAdmin`. Returns KPIs (tenants, revenue, transactions).
- `GET /admin/tenants` — Auth: `requireSuperAdmin`. Returns list of tenants with counts. Tables: `businesses`, `branches`, `transactions`.
- `GET /admin/tenants/:id` — Auth: `requireSuperAdmin`. Returns tenant + `branches`, `stats`. Tables: `businesses`, `branches`, `staff_members`, `products`, `transactions`.
- `POST /admin/tenants/:id/suspend` — Auth: `requireSuperAdmin`. Body `{reason}`. Writes `businesses.settings` JSONB and `admin_audit_logs`.
- `POST /admin/tenants/:id/activate` — Auth: `requireSuperAdmin`. Writes `businesses.settings` and `admin_audit_logs`.
- `GET /admin/audit-logs` — Auth: `requireSuperAdmin`. Query params support `limit`, `offset`, `action`, `targetType`. Reads `admin_audit_logs`.
- `GET /admin/settings` / `PUT /admin/settings` — Auth: `requireSuperAdmin`. Reads/updates `admin_settings`.

Frontend API clients
- `Super-Admin Dashboard` uses `src/api/adminClient.ts` which:
  - Obtains current Supabase session token via `supabase.auth.getSession()` and attaches `Authorization: Bearer <session.access_token>` to Admin API calls.
  - Calls Admin API endpoints listed above.
- Frontend also uses `src/supabase/queries.ts` to call Supabase directly for tenant-scoped queries (web operations) using the anon client.

Supabase RPC / Functions used
- `link_machine_to_owner(p_machine_id TEXT)` — defined in `src/POSSystem/Database/supabase_schema.sql` and called by desktop pairing comment.
- No server-side `validate_license_key` RPC or `tenant_heartbeats` table found — these are recommended additions.
- Note: `admin-api` attempted to call `supabaseAdmin.rpc('jsonb_set', {...})` (in `src/routes/admin.js`) — `jsonb_set` is Postgres built-in and not an exported RPC; the code falls back to safe read+update logic.

---

## 6) MOCK / FAKE DATA AUDIT

Identified fake data and hardcoded test items

1. Developer license key `DevSecret2026` (hardcoded)
- Where: `src/POSSystem/Services/LicenseManager.cs` (`DeveloperSecretKey = "DevSecret2026"`) and `supabase_migration.sql` (seeded `businesses.license_key = 'DevSecret2026'`).
- Real SOT: `license_keys` table with server validation RPC or Admin API. Replace: create `license_keys` table and implement `validate_license_key(license_key, machine_id)`.

2. Developer business id `de000000-0000-0000-0000-000000000001`
- Where: `LicenseManager.cs` `DeveloperBusinessId` and `supabase_migration.sql` seed.
- Replace: real `businesses.id` created via Admin UI/API.

3. Committed Supabase keys (redacted values)
- Where: `Super-Admin Dashboard Design/admin-api/.env` (contains `SUPABASE_SERVICE_ROLE_KEY`) and `Super-Admin Dashboard Design/src/utils/supabase/info.tsx` (`publicAnonKey` fallback).
- Replace: store keys in CI/CD secrets or environment variables during deploy. Remove file(s) from repo and add to `.gitignore`.

4. UI placeholders
- Where: some dashboard components show placeholder text for empty states; no major fake JSON fixtures found.

Fake → Real mapping (summary)
- `DevSecret2026` → store issued license entries in `license_keys` table and validate server-side.
- `DeveloperBusinessId` → real `businesses.id` created by Admin.
- Committed keys → do not store in repo; rotate and put secrets in CI/secret manager.

---

## 7) EXPECTED PRODUCT FLOWS (CURRENT STATUS + MISSING STEPS)

1) Super Admin logs in
- Intended: Frontend `signIn` via Supabase Auth → receives `access_token` → call `GET /admin/me` to prove super-admin privileges.
- Current: Implemented ✅ (files: `src/utils/supabase/client.tsx`, `adminClient.ts`, `admin-api/src/middleware/auth.js`).
- Missing: None functionally; ensure service_role key is secured.

2) Dashboard loads KPI/tenants
- Intended: Dashboard calls `GET /admin/overview` and `GET /admin/tenants` → shows tenants + KPIs.
- Current: Implemented ✅ (admin API computes KPIs from `businesses` and `transactions`).
- Missing: Online/offline status — requires heartbeat/table or derived logic.

3) Suspend/Activate tenant
- Intended: Admin clicks suspend/activate → Admin API updates tenant `settings` JSONB and writes audit log.
- Current: Implemented ✅ (admin API routes exist). `jsonb_set` RPC attempt is fragile but fallback handles update.

4) Assign plan + issue license key
- Intended: Admin creates `plans`, assigns a `business_plans` entry, issues `license_keys` and sends to tenant.
- Current: Partially implemented ❌ — `plans` and `business_plans` tables / APIs are missing. `businesses.license_key` exists (migration), but there is no server-side issuance/validation flow.
- Missing: `plans`, `business_plans`, `license_keys` schema and Admin API endpoints to manage them.

5) Desktop activates license key
- Intended: Desktop calls server `validate_license_key` with machine id + license key, receives `business_id` and plan info, and sets tenant context.
- Current: Desktop validates locally via `LicenseManager.ValidateLicenseKeyWithBusinessIdAsync` (deterministic mapping) or returns trial if offline. Partial 🟡. For canonical security, implement server validation.

6) Dashboard shows realtime status
- Intended: Dashboard either subscribes to `tenant_heartbeats` via Realtime or polls a status endpoint which reads `tenant_heartbeats`.
- Current: Not implemented ❌. Implement server-side heartbeat trigger and Admin API read.

---

## 8) REALTIME ONLINE/OFFLINE DESIGN (NO DESKTOP CHANGES PREFERRED)

Chosen minimal approach: Server-side heartbeat using DB triggers on tables the desktop already writes to (e.g., `transactions`, `products`) — no desktop change required.

SQL (migration) to add
```sql
CREATE TABLE IF NOT EXISTS tenant_heartbeats (
  business_id UUID PRIMARY KEY,
  last_seen TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_tenant_heartbeats_last_seen ON tenant_heartbeats(last_seen DESC);

CREATE OR REPLACE FUNCTION upsert_tenant_heartbeat()
RETURNS trigger AS $$
BEGIN
  IF NEW.business_id IS NULL THEN
    RETURN NEW;
  END IF;

  INSERT INTO tenant_heartbeats (business_id, last_seen)
  VALUES (NEW.business_id, now())
  ON CONFLICT (business_id) DO UPDATE SET last_seen = EXCLUDED.last_seen;

  RETURN NEW;
END;
$$ LANGUAGE plpgsql SECURITY DEFINER;

CREATE TRIGGER transactions_heartbeat AFTER INSERT OR UPDATE ON transactions
FOR EACH ROW EXECUTE FUNCTION upsert_tenant_heartbeat();

CREATE TRIGGER products_heartbeat AFTER INSERT OR UPDATE ON products
FOR EACH ROW EXECUTE FUNCTION upsert_tenant_heartbeat();
```

Admin API changes
- Modify `GET /admin/tenants` to left-join `tenant_heartbeats` and compute `is_online` as `last_seen >= now() - interval '5 minutes'` (configurable threshold).
- Optionally add `GET /admin/tenants/status` returning `business_id, is_online, last_seen` for efficient polling.

Dashboard UI
- Option A (polling): Poll `/admin/tenants` every 30–60s. Simpler.
- Option B (realtime): Subscribe to `tenant_heartbeats` via Supabase Realtime (requires appropriate RLS or Admin API proxy). More complex but near-realtime.

Offline threshold recommendation: start with 5 minutes; allow configuration in `admin_settings`.

Acceptance criteria
- After migration, `GET /admin/tenants` returns an `is_online` boolean consistently reflecting recent server writes.

---

## 9) PLANS + LICENSE KEYS MODEL (PROPOSAL)

Schema (recommended)

1) `plans` table
```sql
CREATE TABLE plans (
  id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  slug TEXT UNIQUE NOT NULL,
  name TEXT NOT NULL,
  price_cents INT DEFAULT 0,
  features JSONB DEFAULT '{}',
  limits JSONB DEFAULT '{}',
  created_at TIMESTAMPTZ DEFAULT NOW()
);
```

2) `business_plans` table
```sql
CREATE TABLE business_plans (
  id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  business_id UUID REFERENCES businesses(id) ON DELETE CASCADE,
  plan_id UUID REFERENCES plans(id),
  status TEXT DEFAULT 'active',
  starts_at TIMESTAMPTZ,
  ends_at TIMESTAMPTZ,
  created_at TIMESTAMPTZ DEFAULT NOW(),
  UNIQUE (business_id)
);
```

3) `license_keys` table
```sql
CREATE TABLE license_keys (
  id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  license_key TEXT UNIQUE NOT NULL,
  business_id UUID REFERENCES businesses(id),
  issued_by UUID REFERENCES super_admins(user_id),
  issued_at TIMESTAMPTZ DEFAULT NOW(),
  expires_at TIMESTAMPTZ,
  status TEXT DEFAULT 'active',
  metadata JSONB DEFAULT '{}'
);
```

Optional: `machine_licenses` for binding license key to `machine_id`.

APIs to implement (Admin API)
- `GET /admin/plans` (list)
- `POST /admin/plans` (create)
- `POST /admin/businesses/:id/assign-plan` (assign plan)
- `POST /admin/licenses` (issue license — returns license key)
- `POST /admin/licenses/validate` (body `{license_key, machine_id}`) — returns `{is_valid, business_id, plan_id, expires_at}`
- `POST /admin/licenses/revoke`

Desktop activation (two approaches)
- Recommended (requires desktop change): Desktop calls `POST /admin/licenses/validate` with `license_key` and `machine_id`. Admin API validates (`license_keys`), optionally binds `machine_licenses`, and returns `business_id` to set `TenantContext`.
- Backwards-compatible (no desktop change): Server issues keys that remain compatible with current deterministic format (`POSKEY-...`) and the Admin system recognizes them. This is insecure and only recommended as transitional.

Constraints & indexes
- Unique on `license_key`.
- Index `business_plans.business_id` and `license_keys.business_id`.

Acceptance: Admin can create plans, assign plans to a business, issue license keys, and desktop can validate via Admin API.

---

## 10) PRIORITIZED ACTION PLAN

P0 (Immediate — 24 hours)
1. Remove committed secrets and rotate keys (critical)
   - Files: `Super-Admin Dashboard Design/admin-api/.env` (remove from repo), `Super-Admin Dashboard Design/src/utils/supabase/info.tsx` (remove hardcoded anon fallback).
   - Actions: `git rm --cached` the `.env`, add to `.gitignore`, rotate service_role key in Supabase, update server env.
   - Acceptance: repo contains no service_role key; Admin API `/ready` checks supabase successfully with new env.

2. Remove seeded dev data from prod migrations
   - File: `supabase_migration.sql` — remove the `INSERT INTO businesses` dev seed referencing `DevSecret2026`.
   - Acceptance: migration file has no developer seeds in production branch.

P1 (Next 1–2 sprints)
1. Stabilize JSONB updates and token verification
   - Files: `admin-api/src/routes/admin.js`, `admin-api/src/lib/supabase.js`.
   - Implement a small SQL wrapper for JSONB set or rely on read+update fallback; add tests.
   - Acceptance: suspend/activate reliably updates `businesses.settings` under all DB versions.

2. Harden token verification & operational monitoring
   - Add logs and rate-limits around `verifySupabaseToken`; ensure suspicious token activity is monitored.
   - Files: `admin-api/src/middleware/auth.js`, `admin-api/src/index.js` (increase monitoring)

3. Add audit retention policy
   - Migration: partition/archive or scheduled cleanup for `admin_audit_logs`.

P2 (Feature work)
1. Implement `tenant_heartbeats` migration + Admin API join for online/offline.
   - Files: create migration SQL; modify `admin-api/src/routes/admin.js` to include `is_online` result.
   - Acceptance: Dashboard shows accurate online/offline within 30–60s.

2. Implement plans & license model
   - Files: create migrations for `plans`, `business_plans`, `license_keys`; add Admin API endpoints (`routes/licenses.js`), update frontend `adminClient` and UI.
   - Acceptance: Admin can create plans, assign them, issue license keys, and desktop can validate.

3. Desktop license validation (if allowed)
   - Files: `src/POSSystem/Services/LicenseManager.cs` change to call Admin API `POST /admin/licenses/validate`.
   - Acceptance: desktop receives authoritative `business_id` from server and sets `TenantContext`.

---

## 11) QUESTIONS I NEED FROM YOU

1. Which exact Supabase project is the production/system-of-record? (project ref / URL)
2. What defines "online" for a tenant in business terms: desktop running, last successful sync, or recent transaction activity? (I recommended last server write within threshold)
3. Do you require branch-level online status or only business-level?
4. What are the plan tiers and what features/limits differ (names and numeric limits)?
5. Is changing the desktop client allowed so it can call a server-side `/admin/licenses/validate` endpoint? Or must the desktop remain unchanged and we remain backward-compatible?
6. Do you want full audit logs retained indefinitely or a retention period (e.g., 90 days / 1 year)? Where should archival live?
7. Should I immediately apply P0 fixes (A), prepare PRs for you to review (B), or wait until you rotate the keys first (C)?
8. Do you have a secrets manager or CI secret storage where I should document how to place rotated `SUPABASE_SERVICE_ROLE_KEY` and `VITE_SUPABASE_ANON_KEY`?

---

If you want me to create PRs for the P0 changes now (remove committed `.env`, update `info.tsx`, remove dev seed), say "Apply P0" and I will: 
- remove the sensitive file from the repo, commit the change, and prepare a small patch that redacts the fallback anon key; and
- create a migration patch removing the dev seed. I will not rotate the key on Supabase — you must rotate the key in your Supabase project and then provide the new key to the server environment.

If you want the exhaustive file-by-file report for *every* file (long), tell me and I will expand the file list.

---

End of audit.
