import { supabaseAdmin, verifySupabaseToken } from '../lib/supabase.js';
import { logger } from '../lib/logger.js';

/**
 * Middleware to authenticate and authorize super admins
 * 
 * 1. Verifies the Supabase access token using supabase.auth.getUser()
 * 2. Checks if user_id exists in super_admins table
 * 3. Verifies is_active = true
 * 
 * NO separate JWT system - uses Supabase Auth tokens directly
 */
export async function requireSuperAdmin(req, res, next) {
    const authHeader = req.headers.authorization;

    if (!authHeader || !authHeader.startsWith('Bearer ')) {
        return res.status(401).json({
            success: false,
            error: { code: 'UNAUTHORIZED', message: 'Missing or invalid authorization header' },
        });
    }

    const token = authHeader.substring(7);

    // Verify the Supabase access token using supabase.auth.getUser()
    const { user, error: tokenError } = await verifySupabaseToken(token);

    if (tokenError || !user) {
        logger.warn({ error: tokenError }, 'Supabase token verification failed');
        return res.status(401).json({
            success: false,
            error: { code: 'INVALID_TOKEN', message: 'Invalid or expired Supabase token' },
        });
    }

    // Check if user_id is in super_admins table
    const { data: superAdmin, error: adminError } = await supabaseAdmin
        .from('super_admins')
        .select('user_id, email, is_active')
        .eq('user_id', user.id)
        .single();

    if (adminError || !superAdmin) {
        logger.warn({ userId: user.id, email: user.email }, 'User is not a super admin');
        return res.status(403).json({
            success: false,
            error: { code: 'FORBIDDEN', message: 'Not authorized as super admin' },
        });
    }

    if (!superAdmin.is_active) {
        logger.warn({ userId: user.id, email: user.email }, 'Super admin account is disabled');
        return res.status(403).json({
            success: false,
            error: { code: 'ACCOUNT_DISABLED', message: 'Super admin account is disabled' },
        });
    }

    // Attach admin info to request
    req.admin = {
        userId: superAdmin.user_id,
        email: superAdmin.email,
        supabaseUser: user,
    };

    // Update last_login_at (fire and forget)
    supabaseAdmin
        .from('super_admins')
        .update({ last_login_at: new Date().toISOString() })
        .eq('user_id', user.id)
        .then(() => { })
        .catch((err) => logger.error({ err }, 'Failed to update last_login_at'));

    next();
}
