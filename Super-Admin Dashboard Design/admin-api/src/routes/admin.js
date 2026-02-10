import { Router } from 'express';
import { requireSuperAdmin } from '../middleware/auth.js';
import { supabaseAdmin } from '../lib/supabase.js';
import { logAuditEvent, getClientIp } from '../services/audit.js';
import { logger } from '../lib/logger.js';

const router = Router();

// All admin routes require super admin authentication
router.use(requireSuperAdmin);

// ============================================
// GET /admin/me - Current admin profile
// ============================================
router.get('/me', async (req, res) => {
    res.json({
        success: true,
        data: {
            userId: req.admin.userId,
            email: req.admin.email,
        },
        meta: {
            requestId: req.requestId,
            timestamp: new Date().toISOString(),
        },
    });
});

// ============================================
// GET /admin/overview - Global KPIs
// ============================================
router.get('/overview', async (req, res, next) => {
    try {
        // Get tenant counts
        const { data: businesses, error: bizError } = await supabaseAdmin
            .from('businesses')
            .select('id, created_at');

        if (bizError) throw bizError;

        // Get transaction totals
        const { data: transactions, error: txError } = await supabaseAdmin
            .from('transactions')
            .select('total, created_at');

        if (txError) throw txError;

        // Calculate KPIs
        const now = new Date();
        const thisMonth = new Date(now.getFullYear(), now.getMonth(), 1);

        const totalTenants = businesses?.length || 0;
        const newTenantsThisMonth = businesses?.filter(b =>
            new Date(b.created_at) >= thisMonth
        ).length || 0;

        const totalRevenue = transactions?.reduce((sum, t) => sum + parseFloat(t.total || 0), 0) || 0;
        const transactionsThisMonth = transactions?.filter(t =>
            new Date(t.created_at) >= thisMonth
        ).length || 0;
        const revenueThisMonth = transactions
            ?.filter(t => new Date(t.created_at) >= thisMonth)
            .reduce((sum, t) => sum + parseFloat(t.total || 0), 0) || 0;

        res.json({
            success: true,
            data: {
                tenants: {
                    total: totalTenants,
                    newThisMonth: newTenantsThisMonth,
                },
                transactions: {
                    total: transactions?.length || 0,
                    thisMonth: transactionsThisMonth,
                },
                revenue: {
                    total: totalRevenue,
                    thisMonth: revenueThisMonth,
                },
            },
            meta: {
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

// ============================================
// GET /admin/tenants - List all tenants
// ============================================
router.get('/tenants', async (req, res, next) => {
    try {
        const { data: tenants, error } = await supabaseAdmin
            .from('businesses')
            .select(`
        id,
        name,
        email,
        license_key,
        settings,
        created_at
      `)
            .order('created_at', { ascending: false });

        if (error) throw error;

        // Get branch counts per tenant
        const tenantIds = tenants?.map(t => t.id) || [];
        const { data: branches } = await supabaseAdmin
            .from('branches')
            .select('id, business_id')
            .in('business_id', tenantIds);

        // Get transaction counts per tenant
        const { data: txCounts } = await supabaseAdmin
            .from('transactions')
            .select('id, business_id')
            .in('business_id', tenantIds);

        // Enrich tenants with counts
        const enrichedTenants = tenants?.map(tenant => ({
            ...tenant,
            branchCount: branches?.filter(b => b.business_id === tenant.id).length || 0,
            transactionCount: txCounts?.filter(t => t.business_id === tenant.id).length || 0,
        })) || [];

        res.json({
            success: true,
            data: enrichedTenants,
            meta: {
                total: enrichedTenants.length,
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

// ============================================
// GET /admin/tenants/:id - Tenant detail
// ============================================
router.get('/tenants/:id', async (req, res, next) => {
    try {
        const { id } = req.params;

        // Get tenant
        const { data: tenant, error: tenantError } = await supabaseAdmin
            .from('businesses')
            .select('*')
            .eq('id', id)
            .single();

        if (tenantError || !tenant) {
            return res.status(404).json({
                success: false,
                error: { code: 'NOT_FOUND', message: 'Tenant not found' },
            });
        }

        // Get branches
        const { data: branches } = await supabaseAdmin
            .from('branches')
            .select('id, name, name_ar, address, is_active, created_at')
            .eq('business_id', id);

        // Get staff count
        const { count: staffCount } = await supabaseAdmin
            .from('staff_members')
            .select('id', { count: 'exact', head: true })
            .eq('business_id', id);

        // Get product count
        const { count: productCount } = await supabaseAdmin
            .from('products')
            .select('id', { count: 'exact', head: true })
            .eq('business_id', id);

        // Get transaction summary
        const { data: transactions } = await supabaseAdmin
            .from('transactions')
            .select('total, created_at')
            .eq('business_id', id);

        const totalRevenue = transactions?.reduce((sum, t) => sum + parseFloat(t.total || 0), 0) || 0;

        res.json({
            success: true,
            data: {
                ...tenant,
                branches: branches || [],
                stats: {
                    branchCount: branches?.length || 0,
                    staffCount: staffCount || 0,
                    productCount: productCount || 0,
                    transactionCount: transactions?.length || 0,
                    totalRevenue,
                },
            },
            meta: {
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

// ============================================
// POST /admin/tenants/:id/suspend - Suspend tenant
// ============================================
router.post('/tenants/:id/suspend', async (req, res, next) => {
    try {
        const { id } = req.params;
        const { reason } = req.body;

        // Update tenant status (add is_active column if not exists via settings)
        const { data: tenant, error } = await supabaseAdmin
            .from('businesses')
            .update({
                settings: supabaseAdmin.rpc('jsonb_set', {
                    target: 'settings',
                    path: '{is_suspended}',
                    value: 'true',
                }),
            })
            .eq('id', id)
            .select()
            .single();

        // If jsonb_set doesn't work, try direct update
        if (error) {
            const { data: currentTenant } = await supabaseAdmin
                .from('businesses')
                .select('settings')
                .eq('id', id)
                .single();

            const updatedSettings = {
                ...(currentTenant?.settings || {}),
                is_suspended: true,
                suspended_at: new Date().toISOString(),
                suspension_reason: reason,
            };

            const { data: updated, error: updateError } = await supabaseAdmin
                .from('businesses')
                .update({ settings: updatedSettings })
                .eq('id', id)
                .select()
                .single();

            if (updateError) throw updateError;

            // Log audit event
            await logAuditEvent({
                adminUserId: req.admin.userId,
                adminEmail: req.admin.email,
                action: 'SUSPEND_TENANT',
                targetType: 'business',
                targetId: id,
                metadata: { reason },
                ipAddress: getClientIp(req),
            });

            logger.info({ tenantId: id, adminEmail: req.admin.email }, 'Tenant suspended');

            return res.json({
                success: true,
                data: updated,
                meta: {
                    requestId: req.requestId,
                    timestamp: new Date().toISOString(),
                },
            });
        }

        // Log audit event
        await logAuditEvent({
            adminUserId: req.admin.userId,
            adminEmail: req.admin.email,
            action: 'SUSPEND_TENANT',
            targetType: 'business',
            targetId: id,
            metadata: { reason },
            ipAddress: getClientIp(req),
        });

        logger.info({ tenantId: id, adminEmail: req.admin.email }, 'Tenant suspended');

        res.json({
            success: true,
            data: tenant,
            meta: {
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

// ============================================
// POST /admin/tenants/:id/activate - Activate tenant
// ============================================
router.post('/tenants/:id/activate', async (req, res, next) => {
    try {
        const { id } = req.params;

        const { data: currentTenant } = await supabaseAdmin
            .from('businesses')
            .select('settings')
            .eq('id', id)
            .single();

        const updatedSettings = {
            ...(currentTenant?.settings || {}),
            is_suspended: false,
            activated_at: new Date().toISOString(),
        };

        const { data: tenant, error } = await supabaseAdmin
            .from('businesses')
            .update({ settings: updatedSettings })
            .eq('id', id)
            .select()
            .single();

        if (error) throw error;

        // Log audit event
        await logAuditEvent({
            adminUserId: req.admin.userId,
            adminEmail: req.admin.email,
            action: 'ACTIVATE_TENANT',
            targetType: 'business',
            targetId: id,
            metadata: {},
            ipAddress: getClientIp(req),
        });

        logger.info({ tenantId: id, adminEmail: req.admin.email }, 'Tenant activated');

        res.json({
            success: true,
            data: tenant,
            meta: {
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

// ============================================
// GET /admin/audit-logs - View audit logs
// ============================================
router.get('/audit-logs', async (req, res, next) => {
    try {
        const { limit = 50, offset = 0, action, targetType } = req.query;

        let query = supabaseAdmin
            .from('admin_audit_logs')
            .select('*')
            .order('created_at', { ascending: false })
            .range(parseInt(offset), parseInt(offset) + parseInt(limit) - 1);

        if (action) {
            query = query.eq('action', action);
        }
        if (targetType) {
            query = query.eq('target_type', targetType);
        }

        const { data: logs, error, count } = await query;

        if (error) throw error;

        res.json({
            success: true,
            data: logs || [],
            meta: {
                total: count,
                limit: parseInt(limit),
                offset: parseInt(offset),
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

// ============================================
// GET /admin/settings - Get global settings
// ============================================
router.get('/settings', async (req, res, next) => {
    try {
        const { data: settings, error } = await supabaseAdmin
            .from('admin_settings')
            .select('key, value, updated_at, updated_by');

        if (error) throw error;

        // Convert to key-value object
        const settingsMap = (settings || []).reduce((acc, s) => {
            acc[s.key] = { value: s.value, updatedAt: s.updated_at, updatedBy: s.updated_by };
            return acc;
        }, {});

        res.json({
            success: true,
            data: settingsMap,
            meta: {
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

// ============================================
// PUT /admin/settings - Update a setting
// ============================================
router.put('/settings', async (req, res, next) => {
    try {
        const { key, value } = req.body;

        if (!key) {
            return res.status(400).json({
                success: false,
                error: { code: 'VALIDATION_ERROR', message: 'Key is required' },
            });
        }

        const { data: setting, error } = await supabaseAdmin
            .from('admin_settings')
            .upsert({
                key,
                value,
                updated_by: req.admin.userId,
                updated_at: new Date().toISOString(),
            }, { onConflict: 'key' })
            .select()
            .single();

        if (error) throw error;

        // Log audit event
        await logAuditEvent({
            adminUserId: req.admin.userId,
            adminEmail: req.admin.email,
            action: 'UPDATE_SETTING',
            targetType: 'setting',
            targetId: key,
            metadata: { value },
            ipAddress: getClientIp(req),
        });

        res.json({
            success: true,
            data: setting,
            meta: {
                requestId: req.requestId,
                timestamp: new Date().toISOString(),
            },
        });
    } catch (err) {
        next(err);
    }
});

export default router;
