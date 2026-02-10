import { supabaseAdmin } from '../lib/supabase.js';
import { logger } from '../lib/logger.js';

/**
 * Log an admin action to the audit log
 * @param {object} params
 * @param {string} params.adminUserId - User ID of the admin performing the action
 * @param {string} params.adminEmail - Email of the admin (cached for readability)
 * @param {string} params.action - Action performed (e.g., 'SUSPEND_TENANT')
 * @param {string} [params.targetType] - Type of target (e.g., 'business')
 * @param {string} [params.targetId] - ID of the target
 * @param {object} [params.metadata] - Additional metadata
 * @param {string} [params.ipAddress] - IP address of the request
 */
export async function logAuditEvent({ adminUserId, adminEmail, action, targetType, targetId, metadata, ipAddress }) {
    try {
        const { error } = await supabaseAdmin.from('admin_audit_logs').insert({
            admin_user_id: adminUserId,
            admin_email: adminEmail,
            action,
            target_type: targetType,
            target_id: targetId,
            metadata,
            ip_address: ipAddress,
        });

        if (error) {
            logger.error({ error, action, adminUserId }, 'Failed to write audit log');
        }
    } catch (err) {
        // Don't throw - audit logging should not break the main operation
        logger.error({ err, action, adminUserId }, 'Audit logging error');
    }
}

/**
 * Get client IP address from request
 */
export function getClientIp(req) {
    return req.headers['x-forwarded-for']?.split(',')[0]?.trim() ||
        req.socket?.remoteAddress ||
        'unknown';
}
