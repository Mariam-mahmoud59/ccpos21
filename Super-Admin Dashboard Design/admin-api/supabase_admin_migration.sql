-- ============================================================
-- SUPER ADMIN DASHBOARD - SUPABASE MIGRATION (UPDATED)
-- Generated: 2026-02-05
-- Purpose: Create tables required for Super Admin Dashboard
-- ============================================================
-- 
-- Run this in your Supabase SQL Editor (Dashboard > SQL Editor)
-- These tables are ONLY accessible via service role (admin API)
-- 
-- IMPORTANT: super_admins is keyed by auth.users.id (user_id)
-- ============================================================

-- ============================================================
-- 1. CREATE SUPER_ADMINS TABLE
-- ============================================================
-- Stores super admin users who can access the dashboard
-- Primary key is user_id from auth.users (Supabase Auth)
-- Email is cached for logging/display purposes

CREATE TABLE IF NOT EXISTS super_admins (
    user_id UUID PRIMARY KEY REFERENCES auth.users(id) ON DELETE CASCADE,
    email TEXT NOT NULL,  -- Cached from auth.users for convenience
    created_at TIMESTAMPTZ DEFAULT NOW(),
    last_login_at TIMESTAMPTZ,
    is_active BOOLEAN DEFAULT true
);

-- Enable RLS but create NO policies
-- This means only service_role can access
ALTER TABLE super_admins ENABLE ROW LEVEL SECURITY;

-- Create index for email lookups (for logging)
CREATE INDEX IF NOT EXISTS idx_super_admins_email ON super_admins(email);

COMMENT ON TABLE super_admins IS 'Super admin users authorized to access the admin dashboard. Keyed by auth.users.id';
COMMENT ON COLUMN super_admins.user_id IS 'References auth.users(id) - the Supabase Auth user ID';
COMMENT ON COLUMN super_admins.email IS 'Cached email from auth.users for logging and display';

-- ============================================================
-- 2. CREATE ADMIN_AUDIT_LOGS TABLE
-- ============================================================
-- Immutable audit log for all admin actions

CREATE TABLE IF NOT EXISTS admin_audit_logs (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    admin_user_id UUID NOT NULL REFERENCES super_admins(user_id),
    admin_email TEXT NOT NULL,  -- Cached for readability
    action TEXT NOT NULL,
    target_type TEXT,
    target_id TEXT,
    metadata JSONB DEFAULT '{}',
    ip_address TEXT,
    created_at TIMESTAMPTZ DEFAULT NOW()
);

-- Enable RLS but create NO policies
ALTER TABLE admin_audit_logs ENABLE ROW LEVEL SECURITY;

-- Create indexes for common queries
CREATE INDEX IF NOT EXISTS idx_audit_logs_admin ON admin_audit_logs(admin_user_id);
CREATE INDEX IF NOT EXISTS idx_audit_logs_action ON admin_audit_logs(action);
CREATE INDEX IF NOT EXISTS idx_audit_logs_target ON admin_audit_logs(target_type, target_id);
CREATE INDEX IF NOT EXISTS idx_audit_logs_created ON admin_audit_logs(created_at DESC);

COMMENT ON TABLE admin_audit_logs IS 'Immutable audit log of all super admin actions';

-- ============================================================
-- 3. CREATE ADMIN_SETTINGS TABLE
-- ============================================================
-- Global settings for the admin dashboard

CREATE TABLE IF NOT EXISTS admin_settings (
    key TEXT PRIMARY KEY,
    value JSONB NOT NULL DEFAULT '{}',
    updated_by UUID REFERENCES super_admins(user_id),
    updated_at TIMESTAMPTZ DEFAULT NOW()
);

-- Enable RLS but create NO policies
ALTER TABLE admin_settings ENABLE ROW LEVEL SECURITY;

COMMENT ON TABLE admin_settings IS 'Global admin dashboard settings (key-value store)';

-- ============================================================
-- 4. SEED DEFAULT SETTINGS
-- ============================================================

INSERT INTO admin_settings (key, value)
VALUES 
    ('maintenance_mode', 'false'),
    ('new_tenant_notifications', 'true'),
    ('max_branches_per_tenant', '10')
ON CONFLICT (key) DO NOTHING;

-- ============================================================
-- NOTE: ADDING A SUPER ADMIN
-- ============================================================
-- To add a super admin, first the user must exist in auth.users
-- (they must have signed up via Supabase Auth)
-- Then run:
--
-- INSERT INTO super_admins (user_id, email, is_active)
-- SELECT id, email, true
-- FROM auth.users
-- WHERE email = 'your-admin@example.com';
-- ============================================================

-- ============================================================
-- VERIFICATION
-- ============================================================

SELECT 'Tables created successfully!' AS status;

-- Show created tables
SELECT table_name 
FROM information_schema.tables 
WHERE table_schema = 'public' 
  AND table_name IN ('super_admins', 'admin_audit_logs', 'admin_settings');
