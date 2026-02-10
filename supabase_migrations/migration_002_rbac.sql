-- Migration 002: Add RBAC permission fields to staff_members table
-- Run this on Supabase SQL Editor to update cloud schema

-- Add RBAC permission columns
ALTER TABLE staff_members ADD COLUMN IF NOT EXISTS can_process_refunds BOOLEAN DEFAULT false;
ALTER TABLE staff_members ADD COLUMN IF NOT EXISTS can_manage_branches BOOLEAN DEFAULT false;
ALTER TABLE staff_members ADD COLUMN IF NOT EXISTS can_access_all_branches BOOLEAN DEFAULT false;

-- Set default permissions for existing Admin staff (level = 2)
UPDATE staff_members 
SET can_process_refunds = true, 
    can_manage_branches = true, 
    can_access_all_branches = true
WHERE level = 2;

-- Set default permissions for existing Manager staff (level = 1)
UPDATE staff_members 
SET can_process_refunds = true, 
    can_manage_branches = false, 
    can_access_all_branches = false
WHERE level = 1;

COMMENT ON COLUMN staff_members.can_process_refunds IS 'Permission to process refunds for completed transactions';
COMMENT ON COLUMN staff_members.can_manage_branches IS 'Permission to create, edit, or delete branches';
COMMENT ON COLUMN staff_members.can_access_all_branches IS 'Permission to view data from all branches';
