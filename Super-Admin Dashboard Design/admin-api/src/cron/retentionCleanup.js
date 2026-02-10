/**
 * Event Retention Cleanup Cron
 * 
 * Runs every 1 hour via setInterval.
 * Deletes activity_events older than N days (default 30, configurable via admin_settings).
 * Batches of 1000 rows, max 5 loops per cycle.
 */

import { supabaseAdmin } from '../lib/supabase.js';
import { logger } from '../lib/logger.js';

const CRON_INTERVAL_MS = 60 * 60 * 1000; // 1 hour
const BATCH_SIZE = 1000;
const MAX_LOOPS = 5;
const DEFAULT_RETENTION_DAYS = 30;

async function getRetentionDays() {
    try {
        const { data, error } = await supabaseAdmin
            .from('admin_settings')
            .select('value')
            .eq('key', 'event_retention_days')
            .single();

        if (error || !data) return DEFAULT_RETENTION_DAYS;
        const days = parseInt(data.value, 10);
        return isNaN(days) || days < 1 ? DEFAULT_RETENTION_DAYS : days;
    } catch {
        return DEFAULT_RETENTION_DAYS;
    }
}

async function cleanupEvents() {
    try {
        const retentionDays = await getRetentionDays();
        const cutoff = new Date(Date.now() - retentionDays * 24 * 60 * 60 * 1000).toISOString();

        let totalDeleted = 0;

        for (let loop = 0; loop < MAX_LOOPS; loop++) {
            // Select IDs to delete (batch)
            const { data: staleEvents, error: selectError } = await supabaseAdmin
                .from('activity_events')
                .select('id')
                .lt('created_at', cutoff)
                .order('created_at', { ascending: true })
                .limit(BATCH_SIZE);

            if (selectError) {
                logger.error({ err: selectError }, 'Retention cleanup: select failed');
                break;
            }

            if (!staleEvents || staleEvents.length === 0) break;

            const ids = staleEvents.map(e => e.id);
            const { error: deleteError } = await supabaseAdmin
                .from('activity_events')
                .delete()
                .in('id', ids);

            if (deleteError) {
                logger.error({ err: deleteError }, 'Retention cleanup: delete failed');
                break;
            }

            totalDeleted += ids.length;

            // If batch was not full, we're done
            if (ids.length < BATCH_SIZE) break;
        }

        if (totalDeleted > 0) {
            logger.info({ totalDeleted, retentionDays }, 'Retention cleanup completed');
        }
    } catch (err) {
        logger.error({ err }, 'Retention cleanup: unexpected error');
    }
}

export function startRetentionCleanup() {
    logger.info({ intervalMs: CRON_INTERVAL_MS }, 'Starting retention cleanup cron');
    // Don't run immediately on start — let the server warm up
    return setInterval(cleanupEvents, CRON_INTERVAL_MS);
}
