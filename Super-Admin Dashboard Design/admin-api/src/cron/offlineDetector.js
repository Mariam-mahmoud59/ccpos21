/**
 * Offline Detection Cron
 * 
 * Runs every 10 seconds via setInterval.
 * Marks devices offline when last_seen_at > 15 seconds ago.
 * Emits device.offline event ONLY on online→offline transition.
 */

import { supabaseAdmin } from '../lib/supabase.js';
import { logger } from '../lib/logger.js';

const CRON_INTERVAL_MS = 10_000;   // 10 seconds
const OFFLINE_THRESHOLD_S = 15;    // 15 seconds

let isRunning = false; // guard against overlapping runs

async function detectOfflineDevices() {
    if (isRunning) {
        logger.debug('Offline detection skipped (previous run still active)');
        return;
    }

    isRunning = true;

    try {
        // Find devices that are online but stale
        const { data: staleDevices, error: queryError } = await supabaseAdmin
            .from('device_heartbeats')
            .select('id, business_id, device_id')
            .eq('is_online', true)
            .lt('last_seen_at', new Date(Date.now() - OFFLINE_THRESHOLD_S * 1000).toISOString());

        if (queryError) {
            logger.error({ err: queryError }, 'Offline detection: query failed');
            return;
        }

        if (!staleDevices || staleDevices.length === 0) return;

        logger.info({ count: staleDevices.length }, 'Offline detection: marking devices offline');

        for (const device of staleDevices) {
            // Mark offline (state transition)
            const { error: updateError } = await supabaseAdmin
                .from('device_heartbeats')
                .update({ is_online: false })
                .eq('id', device.id)
                .eq('is_online', true); // double-check to avoid race

            if (updateError) {
                logger.error({ err: updateError, deviceId: device.device_id }, 'Failed to mark device offline');
                continue;
            }

            // Emit device.offline event
            const { error: eventError } = await supabaseAdmin
                .from('activity_events')
                .insert({
                    business_id: device.business_id,
                    event_type: 'device.offline',
                    severity: 'warning',
                    title: 'Device went offline',
                    detail: { device_id: device.device_id },
                    actor: 'system',
                });

            if (eventError) {
                logger.error({ err: eventError, deviceId: device.device_id }, 'Failed to emit device.offline event');
            }
        }
    } catch (err) {
        logger.error({ err }, 'Offline detection: unexpected error');
    } finally {
        isRunning = false;
    }
}

export function startOfflineDetector() {
    logger.info({ intervalMs: CRON_INTERVAL_MS, thresholdS: OFFLINE_THRESHOLD_S }, 'Starting offline detection cron');
    // Run immediately on start to catch any stale devices
    detectOfflineDevices();
    return setInterval(detectOfflineDevices, CRON_INTERVAL_MS);
}
