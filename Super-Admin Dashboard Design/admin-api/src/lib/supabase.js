import { createClient } from '@supabase/supabase-js';

const supabaseUrl = process.env.SUPABASE_URL;
const supabaseServiceRoleKey = process.env.SUPABASE_SERVICE_ROLE_KEY;

if (!supabaseUrl || !supabaseServiceRoleKey) {
    throw new Error('Missing SUPABASE_URL or SUPABASE_SERVICE_ROLE_KEY environment variables');
}

// Admin client with service role - bypasses RLS
export const supabaseAdmin = createClient(supabaseUrl, supabaseServiceRoleKey, {
    auth: {
        autoRefreshToken: false,
        persistSession: false,
    },
});

/**
 * Verify a Supabase access token and return the user
 * @param {string} token - JWT access token from Supabase Auth
 * @returns {Promise<{user: object | null, error: Error | null}>}
 */
export async function verifySupabaseToken(token) {
    try {
        const { data: { user }, error } = await supabaseAdmin.auth.getUser(token);
        return { user, error };
    } catch (err) {
        return { user: null, error: err };
    }
}
