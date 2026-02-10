-- Migration 001: Add refund tracking fields to transactions table
-- Run this on Supabase SQL Editor to update cloud schema

-- Add refund columns to transactions table
ALTER TABLE transactions ADD COLUMN IF NOT EXISTS refunded_at TIMESTAMPTZ;
ALTER TABLE transactions ADD COLUMN IF NOT EXISTS refund_reason TEXT;
ALTER TABLE transactions ADD COLUMN IF NOT EXISTS refunded_by_staff_id UUID REFERENCES staff_members(id);
ALTER TABLE transactions ADD COLUMN IF NOT EXISTS refunded_by_staff_name TEXT;

-- Create index for querying refunded transactions
CREATE INDEX IF NOT EXISTS idx_transactions_refunded_at ON transactions(refunded_at) WHERE refunded_at IS NOT NULL;

-- Update status enum if needed (PostgreSQL)
DO $$ 
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_type WHERE typname = 'transaction_status') THEN
        CREATE TYPE transaction_status AS ENUM ('Completed', 'Refunded', 'Cancelled');
    END IF;
END $$;

COMMENT ON COLUMN transactions.refunded_at IS 'Timestamp when refund was processed';
COMMENT ON COLUMN transactions.refund_reason IS 'Reason provided for the refund';
COMMENT ON COLUMN transactions.refunded_by_staff_id IS 'Staff member who processed the refund';
