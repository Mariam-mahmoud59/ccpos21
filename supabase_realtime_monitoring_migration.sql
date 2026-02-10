-- ============================================================
-- EAGLE POS — REALTIME MONITORING PATCH MIGRATION
-- Date: 2026-02-10
-- Idempotent: safe to run multiple times
--
-- Fixes applied on top of the base monitoring migration:
-- A) Heartbeat RPC spoofing fix (derive business_id internally)
-- B) RLS hardening (no direct table access for authenticated users)
-- C) CHECK constraints on status/severity columns
-- D) Tenant FK confirmation (businesses table must exist)
-- ============================================================

-- ============================================================
-- PREREQUISITE CHECK: Confirm businesses table exists
-- ============================================================
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.tables
        WHERE table_schema = 'public' AND table_name = 'businesses'
    ) THEN
        RAISE EXCEPTION 'FATAL: businesses table does not exist. Cannot proceed with migration.';
    END IF;
END $$;

-- ============================================================
-- PART 1: EXTEND TRANSACTIONS TABLE
-- ============================================================

ALTER TABLE transactions ADD COLUMN IF NOT EXISTS status TEXT DEFAULT 'succeeded';
ALTER TABLE transactions ADD COLUMN IF NOT EXISTS failure_reason TEXT;
CREATE INDEX IF NOT EXISTS idx_transactions_status ON transactions(status);

-- CHECK constraint: status must be one of the allowed values
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.constraint_column_usage
        WHERE table_name = 'transactions' AND constraint_name = 'chk_transactions_status'
    ) THEN
        ALTER TABLE transactions ADD CONSTRAINT chk_transactions_status
            CHECK (status IN ('pending', 'succeeded', 'failed', 'cancelled'));
    END IF;
END $$;

-- ============================================================
-- PART 2: DEVICE_HEARTBEATS TABLE
-- ============================================================

CREATE TABLE IF NOT EXISTS device_heartbeats (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    business_id UUID NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    device_id TEXT NOT NULL,
    is_online BOOLEAN DEFAULT true,
    last_seen_at TIMESTAMPTZ DEFAULT NOW(),
    app_version TEXT,
    os_info TEXT,
    ip_address TEXT,
    created_at TIMESTAMPTZ DEFAULT NOW(),
    UNIQUE(business_id, device_id)
);

CREATE INDEX IF NOT EXISTS idx_heartbeats_business ON device_heartbeats(business_id);
CREATE INDEX IF NOT EXISTS idx_heartbeats_online ON device_heartbeats(is_online, last_seen_at);

-- ============================================================
-- PART 3: ACTIVITY_EVENTS TABLE
-- ============================================================

CREATE TABLE IF NOT EXISTS activity_events (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    business_id UUID NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    event_type TEXT NOT NULL,
    severity TEXT NOT NULL DEFAULT 'info',
    title TEXT NOT NULL,
    detail JSONB DEFAULT '{}',
    actor TEXT,
    created_at TIMESTAMPTZ DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_activity_events_cursor ON activity_events(created_at DESC, id DESC);
CREATE INDEX IF NOT EXISTS idx_activity_events_business ON activity_events(business_id);
CREATE INDEX IF NOT EXISTS idx_activity_events_type ON activity_events(event_type);
CREATE INDEX IF NOT EXISTS idx_activity_events_severity ON activity_events(severity);
CREATE INDEX IF NOT EXISTS idx_activity_events_created_asc ON activity_events(created_at ASC);

-- CHECK constraint: severity must be one of the allowed values
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.constraint_column_usage
        WHERE table_name = 'activity_events' AND constraint_name = 'chk_activity_events_severity'
    ) THEN
        ALTER TABLE activity_events ADD CONSTRAINT chk_activity_events_severity
            CHECK (severity IN ('info', 'warning', 'error', 'critical'));
    END IF;
END $$;

-- ============================================================
-- PART 4: REFUNDS TABLE
-- ============================================================

CREATE TABLE IF NOT EXISTS refunds (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    business_id UUID NOT NULL REFERENCES businesses(id) ON DELETE CASCADE,
    transaction_id BIGINT REFERENCES transactions(id) ON DELETE SET NULL,
    amount DECIMAL(18,2) NOT NULL,
    reason TEXT,
    status TEXT NOT NULL DEFAULT 'requested',
    requested_by TEXT,
    processed_at TIMESTAMPTZ,
    created_at TIMESTAMPTZ DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_refunds_business ON refunds(business_id);
CREATE INDEX IF NOT EXISTS idx_refunds_transaction ON refunds(transaction_id);
CREATE INDEX IF NOT EXISTS idx_refunds_status ON refunds(status);

-- CHECK constraint: refund status must be one of the allowed values
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.constraint_column_usage
        WHERE table_name = 'refunds' AND constraint_name = 'chk_refunds_status'
    ) THEN
        ALTER TABLE refunds ADD CONSTRAINT chk_refunds_status
            CHECK (status IN ('requested', 'succeeded', 'failed'));
    END IF;
END $$;

-- ============================================================
-- PART 5: ENABLE RLS
-- ============================================================

ALTER TABLE device_heartbeats ENABLE ROW LEVEL SECURITY;
ALTER TABLE activity_events ENABLE ROW LEVEL SECURITY;
ALTER TABLE refunds ENABLE ROW LEVEL SECURITY;

-- ============================================================
-- PART 6: RLS — HARDENED FOR SUPER ADMIN MODEL
-- ============================================================
-- Approach:
--   service_role  → bypasses RLS entirely (built-in Supabase behavior)
--   authenticated → NO direct access to any of these tables
--   Writes come ONLY from:
--     • heartbeat() SECURITY DEFINER function (device_heartbeats + activity_events)
--     • emit_transaction_event() / emit_refund_event() triggers (activity_events)
--     • service_role via admin-api (refunds, activity_events, device_heartbeats)

-- device_heartbeats: DENY all direct access. Writes happen through heartbeat() SECURITY DEFINER.
DROP POLICY IF EXISTS heartbeats_tenant_isolation ON device_heartbeats;
DROP POLICY IF EXISTS heartbeats_deny_all ON device_heartbeats;
CREATE POLICY heartbeats_deny_all ON device_heartbeats
    FOR ALL TO authenticated
    USING (false)
    WITH CHECK (false);

-- activity_events: DENY all direct access for authenticated users.
-- Only SECURITY DEFINER functions (heartbeat, triggers) and service_role can write.
DROP POLICY IF EXISTS activity_events_tenant_isolation ON activity_events;
DROP POLICY IF EXISTS activity_events_super_admin_read ON activity_events;
DROP POLICY IF EXISTS activity_events_tenant_insert ON activity_events;
DROP POLICY IF EXISTS activity_events_deny_read ON activity_events;
DROP POLICY IF EXISTS activity_events_deny_all ON activity_events;

CREATE POLICY activity_events_deny_all ON activity_events
    FOR ALL TO authenticated
    USING (false)
    WITH CHECK (false);

-- refunds: DENY all direct access. All operations via admin-api.
DROP POLICY IF EXISTS refunds_tenant_isolation ON refunds;
DROP POLICY IF EXISTS refunds_deny_all ON refunds;
CREATE POLICY refunds_deny_all ON refunds
    FOR ALL TO authenticated
    USING (false)
    WITH CHECK (false);

-- ============================================================
-- PART 7: HEARTBEAT RPC — SPOOFING-PROOF
-- ============================================================
-- Derives business_id from get_tenant_id(). Caller cannot spoof.
-- SECURITY DEFINER: runs as function owner (bypasses RLS on device_heartbeats).
-- Rate-limit guard: skips if already online and last_seen_at < 2s ago.

CREATE OR REPLACE FUNCTION public.heartbeat(
    p_device_id TEXT,
    p_app_version TEXT DEFAULT NULL,
    p_os_info TEXT DEFAULT NULL,
    p_ip_address TEXT DEFAULT NULL
) RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $$
DECLARE
    v_tenant_text TEXT;
    v_business_id UUID;
    v_was_online BOOLEAN;
    v_last_seen TIMESTAMPTZ;
BEGIN
    -- Step 1: Derive tenant as TEXT (get_tenant_id() returns TEXT)
    v_tenant_text := (SELECT public.get_tenant_id());

    IF v_tenant_text IS NULL OR v_tenant_text = '' THEN
        RAISE EXCEPTION 'heartbeat: no tenant context (get_tenant_id() returned NULL or empty)';
    END IF;

    -- Step 2: Cast TEXT → UUID with clear error
    BEGIN
        v_business_id := v_tenant_text::UUID;
    EXCEPTION WHEN invalid_text_representation THEN
        RAISE EXCEPTION 'heartbeat: get_tenant_id() returned invalid UUID: "%"', v_tenant_text;
    END;

    -- Read current state for this device
    SELECT is_online, last_seen_at INTO v_was_online, v_last_seen
    FROM device_heartbeats
    WHERE business_id = v_business_id AND device_id = p_device_id;

    -- Rate-limit guard: skip if already online and last seen < 2s ago
    IF v_was_online = true AND v_last_seen IS NOT NULL
       AND v_last_seen > NOW() - INTERVAL '2 seconds' THEN
        RETURN;
    END IF;

    -- Upsert (one row per device, no growth)
    INSERT INTO device_heartbeats (business_id, device_id, is_online, last_seen_at, app_version, os_info, ip_address)
    VALUES (v_business_id, p_device_id, true, NOW(), p_app_version, p_os_info, p_ip_address)
    ON CONFLICT (business_id, device_id)
    DO UPDATE SET
        last_seen_at = NOW(),
        is_online = true,
        app_version = COALESCE(EXCLUDED.app_version, device_heartbeats.app_version),
        os_info = COALESCE(EXCLUDED.os_info, device_heartbeats.os_info),
        ip_address = COALESCE(EXCLUDED.ip_address, device_heartbeats.ip_address);

    -- Emit device.online ONLY on state transition (offline → online or first registration)
    IF v_was_online IS NULL OR v_was_online = false THEN
        INSERT INTO activity_events (business_id, event_type, severity, title, detail, actor)
        VALUES (
            v_business_id,
            'device.online',
            'info',
            'Device came online',
            jsonb_build_object('device_id', p_device_id, 'app_version', p_app_version),
            p_device_id
        );
    END IF;
END;
$$;

-- Lock down heartbeat() execution: only authenticated role (Desktop POS calls RPC with JWT)
REVOKE ALL ON FUNCTION public.heartbeat(TEXT, TEXT, TEXT, TEXT) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.heartbeat(TEXT, TEXT, TEXT, TEXT) TO authenticated;

COMMENT ON FUNCTION public.heartbeat(TEXT, TEXT, TEXT, TEXT) IS
    'Desktop POS heartbeat. Derives business_id from get_tenant_id(). Rate-limited (2s). Emits device.online only on transition. Callable by authenticated role only.';

-- ============================================================
-- PART 7b: EMIT_ACTIVITY_EVENT RPC — SPOOFING-PROOF
-- ============================================================
-- Desktop POS calls this to emit app.error and policy.violation events.
-- Derives business_id from get_tenant_id(). Caller cannot spoof.
-- SECURITY DEFINER: runs as function owner (bypasses deny-all RLS on activity_events).

CREATE OR REPLACE FUNCTION public.emit_activity_event(
    p_event_type TEXT,
    p_severity TEXT,
    p_title TEXT,
    p_detail JSONB DEFAULT '{}',
    p_actor TEXT DEFAULT NULL
) RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $$
DECLARE
    v_tenant_text TEXT;
    v_business_id UUID;
BEGIN
    -- Step 1: Allowlist — Desktop POS may only emit these event types
    IF p_event_type NOT IN ('app.error', 'policy.violation') THEN
        RAISE EXCEPTION 'emit_activity_event: event_type "%" is not allowed. Only app.error and policy.violation are permitted.', p_event_type;
    END IF;

    -- Step 2: Derive tenant as TEXT
    v_tenant_text := (SELECT public.get_tenant_id());

    IF v_tenant_text IS NULL OR v_tenant_text = '' THEN
        RAISE EXCEPTION 'emit_activity_event: no tenant context (get_tenant_id() returned NULL or empty)';
    END IF;

    -- Step 2: Cast TEXT → UUID with clear error
    BEGIN
        v_business_id := v_tenant_text::UUID;
    EXCEPTION WHEN invalid_text_representation THEN
        RAISE EXCEPTION 'emit_activity_event: get_tenant_id() returned invalid UUID: "%"', v_tenant_text;
    END;

    -- Step 3: Validate severity
    IF p_severity NOT IN ('info', 'warning', 'error', 'critical') THEN
        RAISE EXCEPTION 'emit_activity_event: invalid severity "%". Must be info/warning/error/critical.', p_severity;
    END IF;

    -- Step 4: Insert event
    INSERT INTO activity_events (business_id, event_type, severity, title, detail, actor)
    VALUES (v_business_id, p_event_type, p_severity, p_title, COALESCE(p_detail, '{}'), p_actor);
END;
$$;

-- Lock down emit_activity_event() execution: only authenticated role
REVOKE ALL ON FUNCTION public.emit_activity_event(TEXT, TEXT, TEXT, JSONB, TEXT) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.emit_activity_event(TEXT, TEXT, TEXT, JSONB, TEXT) TO authenticated;

COMMENT ON FUNCTION public.emit_activity_event(TEXT, TEXT, TEXT, JSONB, TEXT) IS
    'Desktop POS event emitter. Derives business_id from get_tenant_id(). Callable by authenticated role only.';

-- ============================================================
-- PART 8: TRANSACTION EVENT TRIGGER
-- ============================================================

CREATE OR REPLACE FUNCTION public.emit_transaction_event()
RETURNS TRIGGER
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        INSERT INTO activity_events (business_id, event_type, severity, title, detail, actor)
        VALUES (
            NEW.business_id,
            'transaction.' || COALESCE(NEW.status, 'succeeded'),
            CASE
                WHEN NEW.status = 'failed' THEN 'error'
                WHEN NEW.status = 'cancelled' THEN 'warning'
                WHEN NEW.status = 'pending' THEN 'info'
                ELSE 'info'
            END,
            CASE NEW.status
                WHEN 'pending' THEN 'Transaction pending'
                WHEN 'failed' THEN 'Transaction failed'
                WHEN 'cancelled' THEN 'Transaction cancelled'
                ELSE 'Transaction completed'
            END,
            jsonb_build_object(
                'transaction_id', NEW.id,
                'transaction_number', NEW.transaction_number,
                'total', NEW.total,
                'payment_method', NEW.payment_method,
                'failure_reason', NEW.failure_reason
            ),
            COALESCE(NEW.staff_member_id::text, 'system')
        );
        RETURN NEW;
    END IF;

    IF TG_OP = 'UPDATE' AND OLD.status IS DISTINCT FROM NEW.status THEN
        INSERT INTO activity_events (business_id, event_type, severity, title, detail, actor)
        VALUES (
            NEW.business_id,
            'transaction.' || COALESCE(NEW.status, 'succeeded'),
            CASE
                WHEN NEW.status = 'failed' THEN 'error'
                WHEN NEW.status = 'cancelled' THEN 'warning'
                WHEN NEW.status = 'pending' THEN 'info'
                ELSE 'info'
            END,
            CASE NEW.status
                WHEN 'pending' THEN 'Transaction pending'
                WHEN 'failed' THEN 'Transaction failed'
                WHEN 'cancelled' THEN 'Transaction cancelled'
                ELSE 'Transaction status updated'
            END,
            jsonb_build_object(
                'transaction_id', NEW.id,
                'transaction_number', NEW.transaction_number,
                'total', NEW.total,
                'old_status', OLD.status,
                'new_status', NEW.status,
                'failure_reason', NEW.failure_reason
            ),
            COALESCE(NEW.staff_member_id::text, 'system')
        );
    END IF;

    RETURN NEW;
END;
$$;

-- ============================================================
-- PART 9: REFUND EVENT TRIGGER
-- ============================================================

CREATE OR REPLACE FUNCTION public.emit_refund_event()
RETURNS TRIGGER
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        INSERT INTO activity_events (business_id, event_type, severity, title, detail, actor)
        VALUES (
            NEW.business_id,
            'refund.' || NEW.status,
            CASE WHEN NEW.status = 'failed' THEN 'error' ELSE 'info' END,
            CASE NEW.status
                WHEN 'requested' THEN 'Refund requested'
                WHEN 'succeeded' THEN 'Refund processed'
                WHEN 'failed' THEN 'Refund failed'
                ELSE 'Refund event'
            END,
            jsonb_build_object(
                'refund_id', NEW.id,
                'transaction_id', NEW.transaction_id,
                'amount', NEW.amount,
                'reason', NEW.reason
            ),
            COALESCE(NEW.requested_by, 'system')
        );
        RETURN NEW;
    END IF;

    IF TG_OP = 'UPDATE' AND OLD.status IS DISTINCT FROM NEW.status THEN
        INSERT INTO activity_events (business_id, event_type, severity, title, detail, actor)
        VALUES (
            NEW.business_id,
            'refund.' || NEW.status,
            CASE WHEN NEW.status = 'failed' THEN 'error' ELSE 'info' END,
            CASE NEW.status
                WHEN 'succeeded' THEN 'Refund processed'
                WHEN 'failed' THEN 'Refund failed'
                ELSE 'Refund status updated'
            END,
            jsonb_build_object(
                'refund_id', NEW.id,
                'transaction_id', NEW.transaction_id,
                'amount', NEW.amount,
                'old_status', OLD.status,
                'new_status', NEW.status
            ),
            COALESCE(NEW.requested_by, 'system')
        );
    END IF;

    RETURN NEW;
END;
$$;

-- ============================================================
-- PART 10: ATTACH TRIGGERS
-- ============================================================

DROP TRIGGER IF EXISTS trg_transaction_event ON transactions;
CREATE TRIGGER trg_transaction_event
    AFTER INSERT OR UPDATE OF status ON transactions
    FOR EACH ROW EXECUTE FUNCTION emit_transaction_event();

DROP TRIGGER IF EXISTS trg_refund_event ON refunds;
CREATE TRIGGER trg_refund_event
    AFTER INSERT OR UPDATE OF status ON refunds
    FOR EACH ROW EXECUTE FUNCTION emit_refund_event();

-- ============================================================
-- PART 11: SUPABASE REALTIME PUBLICATION
-- ============================================================

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_publication_tables
        WHERE pubname = 'supabase_realtime' AND tablename = 'activity_events'
    ) THEN
        ALTER PUBLICATION supabase_realtime ADD TABLE activity_events;
    END IF;
END $$;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_publication_tables
        WHERE pubname = 'supabase_realtime' AND tablename = 'device_heartbeats'
    ) THEN
        ALTER PUBLICATION supabase_realtime ADD TABLE device_heartbeats;
    END IF;
END $$;

-- ============================================================
-- PART 12: SEED RETENTION SETTING
-- ============================================================

INSERT INTO admin_settings (key, value)
VALUES ('event_retention_days', '30')
ON CONFLICT (key) DO NOTHING;

-- ============================================================
-- VERIFICATION
-- ============================================================

SELECT '--- NEW TABLES ---' AS section;
SELECT table_name
FROM information_schema.tables
WHERE table_schema = 'public'
  AND table_name IN ('device_heartbeats', 'activity_events', 'refunds')
ORDER BY table_name;

SELECT '--- TRANSACTIONS COLUMNS ---' AS section;
SELECT column_name, data_type, column_default
FROM information_schema.columns
WHERE table_name = 'transactions'
  AND column_name IN ('status', 'failure_reason')
ORDER BY column_name;

SELECT '--- CHECK CONSTRAINTS ---' AS section;
SELECT conname, conrelid::regclass AS table_name, pg_get_constraintdef(oid) AS definition
FROM pg_constraint
WHERE conname IN ('chk_transactions_status', 'chk_refunds_status', 'chk_activity_events_severity');

SELECT '--- TRIGGERS ---' AS section;
SELECT trigger_name, event_object_table
FROM information_schema.triggers
WHERE trigger_schema = 'public'
  AND trigger_name IN ('trg_transaction_event', 'trg_refund_event');

SELECT '--- RLS POLICIES ---' AS section;
SELECT tablename, policyname, cmd
FROM pg_policies
WHERE schemaname = 'public'
  AND tablename IN ('device_heartbeats', 'activity_events', 'refunds')
ORDER BY tablename, policyname;

SELECT '--- REALTIME PUBLICATION ---' AS section;
SELECT tablename FROM pg_publication_tables WHERE pubname = 'supabase_realtime' ORDER BY tablename;

SELECT 'PATCH MIGRATION COMPLETE' AS result;
