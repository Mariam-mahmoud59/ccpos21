# Eagle POS — Implementation Plan (Final)

## Firm Architectural Decisions

### 1. Tenant Source of Truth

**DECISION: `businesses` table. FK = `businesses(id)`. RLS via `get_tenant_id()`.**

The codebase has two tenant-adjacent tables:

| Table | Role | Used by |
|-------|------|---------|
| `businesses` | **Multi-tenant anchor** — RLS policies on products, transactions, staff_members, branches all compare `business_id::text = get_tenant_id()` | admin-api, all RLS, branches FK |
| `business_profiles` | Machine-to-owner pairing via `owner_id → auth.users(id)`. Separate concern | Desktop POS linking flow only |

`get_tenant_id()` resolves from `app.tenant_id` GUC setting **or** the JWT claim `business_id`. Both return a `businesses.id` UUID. Every existing RLS policy in the system references this function.

**All three new tables** (`device_heartbeats`, `activity_events`, `refunds`) will have:
- `business_id UUID NOT NULL REFERENCES businesses(id) ON DELETE CASCADE`
- RLS policy: `business_id::text = (SELECT public.get_tenant_id())`

`business_profiles` is **not modified** and **not referenced** by any new table.

---

### 2. Transaction Lifecycle Defaults

**DECISION: TEXT column `status` with DEFAULT `'succeeded'`. No backfill. No Postgres ENUM.**

| Column | Type | Default | Nullable |
|--------|------|---------|----------|
| `status` | TEXT | `'succeeded'` | NOT NULL (via default) |
| `failure_reason` | TEXT | NULL | YES |

Valid `status` values: **`succeeded`**, **`failed`**, **`cancelled`**

**Why DEFAULT `'succeeded'`:**
- All existing rows in `transactions` represent completed sales — the desktop POS only inserts on success today
- Postgres ≥ 11 applies `DEFAULT` as a metadata-only operation — no table rewrite, no backfill needed
- Desktop POS can adopt the new column incrementally: if it sets nothing, the default applies correctly

**Why TEXT, not ENUM:**
- Every other type-like column in the schema uses TEXT (`payment_method`, `product_type`, `plan_name`)
- Adding future statuses to an ENUM requires `ALTER TYPE ... ADD VALUE` inside a transaction, which Postgres doesn't allow. TEXT avoids this

---

### 3. Heartbeat Table Design

**DECISION: Stateful single-row-per-device upsert. NOT an append log.**

```
device_heartbeats
├── id                UUID PK
├── business_id       UUID FK → businesses(id), NOT NULL
├── device_id         TEXT NOT NULL
├── is_online         BOOLEAN DEFAULT true
├── last_seen_at      TIMESTAMPTZ DEFAULT NOW()
├── app_version       TEXT (nullable)
├── os_info           TEXT (nullable)
├── ip_address        TEXT (nullable)
├── created_at        TIMESTAMPTZ DEFAULT NOW()
└── UNIQUE(business_id, device_id)
```

**How it works:**
- Desktop POS calls `heartbeat()` RPC → `INSERT ... ON CONFLICT DO UPDATE SET last_seen_at = NOW(), is_online = true`
- **Always one row per device.** `last_seen_at` is overwritten, not appended. Zero row growth
- Event emission happens **only on `is_online` state transition** (false→true), not on every heartbeat
- The `heartbeat()` function checks `is_online` before the upsert. If it was `false` (or row didn't exist), it inserts a `device.online` event into `activity_events`. Otherwise, it only updates `last_seen_at` — no event, no spam

---

### 4. Offline Cron Interval & Threshold

**DECISION: Heartbeat every 5s. Cron every 10s. Offline threshold: 15s.**

| Parameter | Value | Fixed |
|-----------|-------|-------|
| Desktop heartbeat interval | 5 seconds | Yes |
| admin-api cron poll interval | 10 seconds | Yes |
| Offline threshold | 15 seconds (3× heartbeat) | Yes |

**Implementation:** `setInterval` in admin-api [index.js](file:///w:/Thetatch/Work/CC_POS-main/Super-Admin%20Dashboard%20Design/admin-api/src/index.js), started after `app.listen()`.

**Offline cron logic:**
1. `SELECT * FROM device_heartbeats WHERE is_online = true AND last_seen_at < NOW() - INTERVAL '15 seconds'`
2. For each returned row: `UPDATE SET is_online = false` + `INSERT INTO activity_events` with `event_type = 'device.offline'`
3. Events fire **only once per transition** — subsequent cron runs skip devices already marked `is_online = false`

**Why these numbers:**
- 5s heartbeat = 12 RPCs/min/device. Well within Supabase Free tier (~500 RPCs/min)
- 15s threshold = tolerates 2 consecutive missed heartbeats before declaring offline
- 10s cron = worst-case detection latency is 25s (missed at T=0, cron runs at T=10, next at T=20, catches at T=20+). Typical case is ~15-20s

---

### 5. Realtime Access Model

**DECISION: Dashboard fetches all data through admin-api only. Admin-api uses service_role (bypasses RLS). No RLS bypass policies for super admins. No direct Supabase Realtime subscription from dashboard.**

**Dashboard → admin-api polling:**

| Endpoint | Interval | Data |
|----------|----------|------|
| `GET /admin/activity?since={iso_timestamp}` | Every 5 seconds | New `activity_events` since last fetch |
| `GET /admin/kpis` | Every 60 seconds | Aggregated KPIs |
| `GET /admin/devices` | Every 10 seconds | Device online/offline status |

**Why polling, not Supabase Realtime from dashboard:**
- Supabase Realtime respects RLS. A super admin browser client would need a RLS policy that says "if you're a super admin, you can read all tenants' events." This creates a security surface that doesn't exist today
- admin-api already has service_role and [requireSuperAdmin](file:///w:/Thetatch/Work/CC_POS-main/Super-Admin%20Dashboard%20Design/admin-api/src/middleware/auth.js#4-76) middleware. Using it as the single gateway keeps the security model unchanged
- Polling at 5s gives <5s latency for activity feed — indistinguishable from "realtime" for a monitoring dashboard

**Supabase Realtime publication still needed:**
- `activity_events` is added to `supabase_realtime` publication — not for the dashboard, but for the admin-api's internal subscription (service_role, server-side). This is how admin-api gets push notifications to avoid polling Supabase itself
- admin-api subscribes once via service_role → buffers events in memory → serves them to dashboard on poll

---

## Data Model (Complete)

### New Tables

```
device_heartbeats               activity_events                 refunds
─────────────────               ───────────────                 ───────
id          UUID PK             id          UUID PK             id              UUID PK
business_id UUID FK → biz       business_id UUID FK → biz       business_id     UUID FK → biz
device_id   TEXT                event_type  TEXT                transaction_id  UUID FK → txn
is_online   BOOLEAN             severity    TEXT                amount          DECIMAL(18,2)
last_seen_at TIMESTAMPTZ        title       TEXT                reason          TEXT
app_version TEXT                detail      JSONB               status          TEXT
os_info     TEXT                actor       TEXT                requested_by    TEXT
ip_address  TEXT                created_at  TIMESTAMPTZ         processed_at    TIMESTAMPTZ
created_at  TIMESTAMPTZ                                         created_at      TIMESTAMPTZ
UNIQUE(business_id, device_id)
```

### Modified Tables

```
transactions (existing)
───────────────────────
+ status         TEXT DEFAULT 'succeeded'     ← NEW
+ failure_reason TEXT                         ← NEW
  (all existing columns unchanged)
```

### Event Types in `activity_events`

| event_type | Emitted by | Trigger condition |
|------------|-----------|-------------------|
| `transaction.succeeded` | DB trigger on transactions | INSERT with status=succeeded, or UPDATE where status changes to succeeded |
| `transaction.failed` | DB trigger on transactions | INSERT with status=failed, or UPDATE where status changes to failed |
| `transaction.cancelled` | DB trigger on transactions | INSERT with status=cancelled, or UPDATE where status changes to cancelled |
| `refund.requested` | DB trigger on refunds | INSERT with status=requested |
| `refund.succeeded` | DB trigger on refunds | UPDATE where status changes to succeeded |
| `refund.failed` | DB trigger on refunds | UPDATE where status changes to failed |
| `device.online` | `heartbeat()` RPC | `is_online` transitions from false→true (or first registration) |
| `device.offline` | admin-api cron | `is_online` transitions from true→false (stale threshold) |
| `app.error` | Desktop POS direct INSERT | Unhandled exception caught by POS |
| `policy.violation` | Desktop POS direct INSERT | Rule violation detected by POS |

---

## RLS Policies (Plain English)

| Table | Rule |
|-------|------|
| `device_heartbeats` | A row is accessible if `business_id` matches `get_tenant_id()`. Service_role bypasses (admin-api) |
| `activity_events` | A row is accessible if `business_id` matches `get_tenant_id()`. Service_role bypasses (admin-api) |
| `refunds` | A row is accessible if `business_id` matches `get_tenant_id()`. Service_role bypasses (admin-api) |

**No additional policies for super admins.** Cross-tenant access is exclusively through admin-api using service_role.

---

## Admin-API Changes Summary

### Cron Jobs (started in [index.js](file:///w:/Thetatch/Work/CC_POS-main/Super-Admin%20Dashboard%20Design/admin-api/src/index.js) after `app.listen()`)

| Job | Interval | Action |
|-----|----------|--------|
| Offline detector | 10s | Mark stale devices offline, emit `device.offline` events |
| Event retention | 1 hour | Delete `activity_events` older than 30 days in 1000-row batches (max 5 iterations) |

### New Endpoints (all under [requireSuperAdmin](file:///w:/Thetatch/Work/CC_POS-main/Super-Admin%20Dashboard%20Design/admin-api/src/middleware/auth.js#4-76))

| Endpoint | Returns |
|----------|---------|
| `GET /admin/kpis` | Total tenants, revenue today, revenue 30d, revenue all-time, devices online/offline, top 10 tenants |
| `GET /admin/activity?since=&limit=` | Recent activity events, optionally filtered by timestamp |
| `GET /admin/devices` | All devices with online/offline status |
| `GET /admin/tenants/:id/refunds` | Refunds for a specific tenant |

---

## Dashboard Integration

| Widget | Data source | Refresh |
|--------|------------|---------|
| Recent Activity feed | `GET /admin/activity?since=` | Poll every 5s, prepend new events |
| KPI cards | `GET /admin/kpis` | Fetch on mount, re-fetch every 60s |
| Device status | `GET /admin/devices` | Poll every 10s |
| Error/violation alerts | From activity polling | Show toast when `severity = error` or `critical` |

---

## Risks & Mitigations

| Risk | Mitigation |
|------|------------|
| `activity_events` unbounded growth | Retention cron: batch-delete events > 30 days, hourly |
| admin-api crash → offline detection stops | Cron catches up on restart (scans all stale devices immediately). Add process manager (PM2/systemd) |
| Trigger adds latency to transaction INSERT | Single INSERT into activity_events: <5ms overhead. Measurable in staging |
| Desktop POS forgets to set `status` | DEFAULT `'succeeded'` handles this — no data corruption |
| Dashboard polling at 5s feels laggy | 5s is sufficient for monitoring. Can reduce to 2s if needed without architectural changes |

---

**READY FOR APPROVAL**
