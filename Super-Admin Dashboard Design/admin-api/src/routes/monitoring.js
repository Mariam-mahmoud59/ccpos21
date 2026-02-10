/**
 * Monitoring Routes
 * 
 * Endpoints for realtime monitoring:
 * - GET /admin/kpis          — Dashboard KPI aggregates
 * - GET /admin/activity      — Cursor-paginated activity feed
 * - GET /admin/devices       — Device online/offline status
 * - GET /admin/tenants/:id/refunds — Tenant refund list
 */

import express from 'express';
import { supabaseAdmin } from '../lib/supabase.js';
import { requireSuperAdmin } from '../middleware/auth.js';
import { logger } from '../lib/logger.js';

const router = express.Router();

// ============================================
// GET /admin/kpis — Dashboard KPI aggregates
// ============================================
router.get('/kpis', requireSuperAdmin, async (req, res) => {
    try {
        // Parallel queries for KPI data
        const todayStart = new Date();
        todayStart.setHours(0, 0, 0, 0);
        const todayISO = todayStart.toISOString();

        const thirtyDaysAgo = new Date(Date.now() - 30 * 24 * 60 * 60 * 1000).toISOString();

        const [
            tenantsResult,
            devicesResult,
            txTodayResult,
            txAllResult,
            tx30dResult,
        ] = await Promise.all([
            // Total tenants
            supabaseAdmin.from('businesses').select('id', { count: 'exact', head: true }),
            // Device counts
            supabaseAdmin.from('device_heartbeats').select('id, is_online'),
            // Transactions today (with total sum)
            supabaseAdmin.from('transactions').select('total').gte('created_at', todayISO),
            // All-time transactions
            supabaseAdmin.from('transactions').select('total'),
            // Last 30 days transactions
            supabaseAdmin.from('transactions').select('total').gte('created_at', thirtyDaysAgo),
        ]);

        const devicesOnline = devicesResult.data?.filter(d => d.is_online).length || 0;
        const devicesOffline = devicesResult.data?.filter(d => !d.is_online).length || 0;

        const sumTotal = (rows) => (rows || []).reduce((sum, r) => sum + (parseFloat(r.total) || 0), 0);

        // Top 10 tenants by revenue (all-time)
        const { data: tenantsList } = await supabaseAdmin
            .from('businesses')
            .select('id, name');

        let topTenants = [];
        if (tenantsList && tenantsList.length > 0) {
            // Get transaction sums per tenant
            const { data: allTx } = await supabaseAdmin
                .from('transactions')
                .select('business_id, total');

            if (allTx) {
                const revenueByTenant = {};
                for (const tx of allTx) {
                    if (!tx.business_id) continue;
                    revenueByTenant[tx.business_id] = (revenueByTenant[tx.business_id] || 0) + (parseFloat(tx.total) || 0);
                }

                topTenants = tenantsList
                    .map(t => ({ id: t.id, name: t.name, revenue: revenueByTenant[t.id] || 0 }))
                    .sort((a, b) => b.revenue - a.revenue)
                    .slice(0, 10);
            }
        }

        res.json({
            success: true,
            data: {
                totalTenants: tenantsResult.count || 0,
                revenueToday: sumTotal(txTodayResult.data),
                revenueLast30Days: sumTotal(tx30dResult.data),
                revenueAllTime: sumTotal(txAllResult.data),
                transactionsToday: txTodayResult.data?.length || 0,
                transactionsAllTime: txAllResult.data?.length || 0,
                devicesOnline,
                devicesOffline,
                topTenants,
            },
            meta: { timestamp: new Date().toISOString() },
        });
    } catch (err) {
        logger.error({ err }, 'Failed to fetch KPIs');
        res.status(500).json({
            success: false,
            error: { code: 'KPI_ERROR', message: 'Failed to fetch KPIs' },
        });
    }
});

// ============================================
// GET /admin/activity — Cursor-paginated activity feed
// ============================================
// Cursor params: cursor_created_at, cursor_id, limit
// Returns events OLDER than the cursor (for scrolling down)
// If no cursor, returns the most recent events
router.get('/activity', requireSuperAdmin, async (req, res) => {
    try {
        const limit = Math.min(parseInt(req.query.limit) || 50, 200);
        const cursorCreatedAt = req.query.cursor_created_at;
        const cursorId = req.query.cursor_id;

        let query = supabaseAdmin
            .from('activity_events')
            .select('*')
            .order('created_at', { ascending: false })
            .order('id', { ascending: false })
            .limit(limit);

        // Apply cursor for keyset pagination
        if (cursorCreatedAt && cursorId) {
            // Fetch events older than the cursor
            // (created_at < cursor) OR (created_at = cursor AND id < cursor_id)
            query = query.or(
                `created_at.lt.${cursorCreatedAt},and(created_at.eq.${cursorCreatedAt},id.lt.${cursorId})`
            );
        }

        // Optional filters
        if (req.query.event_type) {
            query = query.eq('event_type', req.query.event_type);
        }
        if (req.query.severity) {
            query = query.eq('severity', req.query.severity);
        }
        if (req.query.business_id) {
            query = query.eq('business_id', req.query.business_id);
        }

        // "since" param: fetch events NEWER than this timestamp (for polling)
        if (req.query.since) {
            query = supabaseAdmin
                .from('activity_events')
                .select('*')
                .gt('created_at', req.query.since)
                .order('created_at', { ascending: false })
                .order('id', { ascending: false })
                .limit(limit);

            // Re-apply filters
            if (req.query.event_type) {
                query = query.eq('event_type', req.query.event_type);
            }
            if (req.query.severity) {
                query = query.eq('severity', req.query.severity);
            }
            if (req.query.business_id) {
                query = query.eq('business_id', req.query.business_id);
            }
        }

        const { data: events, error } = await query;

        if (error) {
            logger.error({ err: error }, 'Failed to fetch activity events');
            return res.status(500).json({
                success: false,
                error: { code: 'ACTIVITY_ERROR', message: 'Failed to fetch activity' },
            });
        }

        // Build next cursor from last event
        const nextCursor = events && events.length === limit
            ? {
                cursor_created_at: events[events.length - 1].created_at,
                cursor_id: events[events.length - 1].id,
            }
            : null;

        res.json({
            success: true,
            data: events || [],
            meta: {
                timestamp: new Date().toISOString(),
                count: events?.length || 0,
                nextCursor,
            },
        });
    } catch (err) {
        logger.error({ err }, 'Failed to fetch activity');
        res.status(500).json({
            success: false,
            error: { code: 'ACTIVITY_ERROR', message: 'Failed to fetch activity' },
        });
    }
});

// ============================================
// GET /admin/devices — Device status
// ============================================
router.get('/devices', requireSuperAdmin, async (req, res) => {
    try {
        let query = supabaseAdmin
            .from('device_heartbeats')
            .select('*, businesses(name)')
            .order('last_seen_at', { ascending: false });

        if (req.query.business_id) {
            query = query.eq('business_id', req.query.business_id);
        }

        if (req.query.is_online !== undefined) {
            query = query.eq('is_online', req.query.is_online === 'true');
        }

        const { data: devices, error } = await query;

        if (error) {
            logger.error({ err: error }, 'Failed to fetch devices');
            return res.status(500).json({
                success: false,
                error: { code: 'DEVICES_ERROR', message: 'Failed to fetch devices' },
            });
        }

        res.json({
            success: true,
            data: devices || [],
            meta: {
                timestamp: new Date().toISOString(),
                total: devices?.length || 0,
                online: devices?.filter(d => d.is_online).length || 0,
                offline: devices?.filter(d => !d.is_online).length || 0,
            },
        });
    } catch (err) {
        logger.error({ err }, 'Failed to fetch devices');
        res.status(500).json({
            success: false,
            error: { code: 'DEVICES_ERROR', message: 'Failed to fetch devices' },
        });
    }
});

// ============================================
// GET /admin/tenants/:id/refunds — Tenant refunds
// ============================================
router.get('/tenants/:id/refunds', requireSuperAdmin, async (req, res) => {
    try {
        const { id } = req.params;
        const limit = Math.min(parseInt(req.query.limit) || 50, 200);
        const offset = parseInt(req.query.offset) || 0;

        const { data: refunds, error, count } = await supabaseAdmin
            .from('refunds')
            .select('*, transactions(transaction_number, total, payment_method)', { count: 'exact' })
            .eq('business_id', id)
            .order('created_at', { ascending: false })
            .range(offset, offset + limit - 1);

        if (error) {
            logger.error({ err: error }, 'Failed to fetch refunds');
            return res.status(500).json({
                success: false,
                error: { code: 'REFUNDS_ERROR', message: 'Failed to fetch refunds' },
            });
        }

        res.json({
            success: true,
            data: refunds || [],
            meta: {
                timestamp: new Date().toISOString(),
                total: count || 0,
                limit,
                offset,
            },
        });
    } catch (err) {
        logger.error({ err }, 'Failed to fetch refunds');
        res.status(500).json({
            success: false,
            error: { code: 'REFUNDS_ERROR', message: 'Failed to fetch refunds' },
        });
    }
});

export default router;
