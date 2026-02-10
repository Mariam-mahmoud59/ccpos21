/**
 * Admin API Client
 * 
 * Client for communicating with the Thin Admin API.
 * All super admin operations go through this API.
 */

import { supabase } from '../supabase/queries';

const ADMIN_API_URL = import.meta.env.VITE_ADMIN_API_URL || 'http://localhost:3001';

interface ApiResponse<T> {
    success: boolean;
    data?: T;
    error?: {
        code: string;
        message: string;
    };
    meta?: {
        requestId: string;
        timestamp: string;
        total?: number;
    };
}

/**
 * Make an authenticated request to the Admin API
 */
async function adminFetch<T>(
    endpoint: string,
    options: RequestInit = {}
): Promise<ApiResponse<T>> {
    // Get current Supabase session token
    const { data: { session } } = await supabase.auth.getSession();

    if (!session?.access_token) {
        return {
            success: false,
            error: { code: 'NO_SESSION', message: 'Not authenticated' },
        };
    }

    const headers: HeadersInit = {
        'Content-Type': 'application/json',
        'Authorization': `Bearer ${session.access_token}`,
        'X-Request-Id': crypto.randomUUID(),
        ...options.headers,
    };

    try {
        const response = await fetch(`${ADMIN_API_URL}${endpoint}`, {
            ...options,
            headers,
        });

        const data = await response.json();
        return data;
    } catch (error) {
        console.error('Admin API request failed:', error);
        return {
            success: false,
            error: { code: 'NETWORK_ERROR', message: 'Failed to connect to admin API' },
        };
    }
}

// ============================================
// Admin Profile
// ============================================

export interface AdminProfile {
    id: string;
    email: string;
}

export async function getAdminMe(): Promise<ApiResponse<AdminProfile>> {
    return adminFetch('/admin/me');
}

// ============================================
// Overview / KPIs
// ============================================

export interface OverviewData {
    tenants: {
        total: number;
        newThisMonth: number;
    };
    transactions: {
        total: number;
        thisMonth: number;
    };
    revenue: {
        total: number;
        thisMonth: number;
    };
}

export async function getOverview(): Promise<ApiResponse<OverviewData>> {
    return adminFetch('/admin/overview');
}

// ============================================
// Tenants
// ============================================

export interface Tenant {
    id: string;
    name: string;
    email: string | null;
    license_key: string | null;
    settings: Record<string, unknown> | null;
    created_at: string;
    branchCount: number;
    transactionCount: number;
}

export interface TenantDetail extends Tenant {
    branches: Branch[];
    stats: {
        branchCount: number;
        staffCount: number;
        productCount: number;
        transactionCount: number;
        totalRevenue: number;
    };
}

export interface Branch {
    id: string;
    name: string;
    name_ar: string | null;
    address: string | null;
    is_active: boolean;
    created_at: string;
}

export async function getTenants(): Promise<ApiResponse<Tenant[]>> {
    return adminFetch('/admin/tenants');
}

export async function getTenantById(id: string): Promise<ApiResponse<TenantDetail>> {
    return adminFetch(`/admin/tenants/${id}`);
}

export async function suspendTenant(id: string, reason?: string): Promise<ApiResponse<Tenant>> {
    return adminFetch(`/admin/tenants/${id}/suspend`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
    });
}

export async function activateTenant(id: string): Promise<ApiResponse<Tenant>> {
    return adminFetch(`/admin/tenants/${id}/activate`, {
        method: 'POST',
    });
}

// ============================================
// Audit Logs
// ============================================

export interface AuditLog {
    id: string;
    admin_email: string;
    action: string;
    target_type: string | null;
    target_id: string | null;
    metadata: Record<string, unknown> | null;
    ip_address: string | null;
    created_at: string;
}

export interface GetAuditLogsParams {
    limit?: number;
    offset?: number;
    action?: string;
    targetType?: string;
}

export async function getAuditLogs(params: GetAuditLogsParams = {}): Promise<ApiResponse<AuditLog[]>> {
    const queryParams = new URLSearchParams();
    if (params.limit) queryParams.set('limit', String(params.limit));
    if (params.offset) queryParams.set('offset', String(params.offset));
    if (params.action) queryParams.set('action', params.action);
    if (params.targetType) queryParams.set('targetType', params.targetType);

    const query = queryParams.toString();
    return adminFetch(`/admin/audit-logs${query ? `?${query}` : ''}`);
}

// ============================================
// Settings
// ============================================

export interface Setting {
    value: unknown;
    updatedAt: string;
    updatedBy: string | null;
}

export type SettingsMap = Record<string, Setting>;

export async function getSettings(): Promise<ApiResponse<SettingsMap>> {
    return adminFetch('/admin/settings');
}

export async function updateSetting(key: string, value: unknown): Promise<ApiResponse<unknown>> {
    return adminFetch('/admin/settings', {
        method: 'PUT',
        body: JSON.stringify({ key, value }),
    });
}

// ============================================
// Health Checks
// ============================================

export async function checkApiHealth(): Promise<boolean> {
    try {
        const response = await fetch(`${ADMIN_API_URL}/health`);
        return response.ok;
    } catch {
        return false;
    }
}

// ============================================
// Monitoring — KPIs
// ============================================

export interface KpiData {
    totalTenants: number;
    revenueToday: number;
    revenueLast30Days: number;
    revenueAllTime: number;
    transactionsToday: number;
    transactionsAllTime: number;
    devicesOnline: number;
    devicesOffline: number;
    topTenants: { id: string; name: string; revenue: number }[];
}

export async function getKpis(): Promise<ApiResponse<KpiData>> {
    return adminFetch('/admin/kpis');
}

// ============================================
// Monitoring — Activity Feed
// ============================================

export interface ActivityEvent {
    id: string;
    business_id: string;
    event_type: string;
    severity: 'info' | 'warning' | 'error' | 'critical';
    title: string;
    detail: Record<string, unknown>;
    actor: string | null;
    created_at: string;
}

export interface ActivityCursor {
    cursor_created_at: string;
    cursor_id: string;
}

export interface GetActivityParams {
    cursor_created_at?: string;
    cursor_id?: string;
    since?: string;
    limit?: number;
    event_type?: string;
    severity?: string;
}

export async function getActivity(params: GetActivityParams = {}): Promise<ApiResponse<ActivityEvent[]> & { meta?: { nextCursor?: ActivityCursor | null } }> {
    const queryParams = new URLSearchParams();
    if (params.limit) queryParams.set('limit', String(params.limit));
    if (params.cursor_created_at) queryParams.set('cursor_created_at', params.cursor_created_at);
    if (params.cursor_id) queryParams.set('cursor_id', params.cursor_id);
    if (params.since) queryParams.set('since', params.since);
    if (params.event_type) queryParams.set('event_type', params.event_type);
    if (params.severity) queryParams.set('severity', params.severity);

    const query = queryParams.toString();
    return adminFetch(`/admin/activity${query ? `?${query}` : ''}`);
}

// ============================================
// Monitoring — Devices
// ============================================

export interface DeviceStatus {
    id: string;
    business_id: string;
    device_id: string;
    is_online: boolean;
    last_seen_at: string;
    app_version: string | null;
    os_info: string | null;
    ip_address: string | null;
    created_at: string;
    businesses?: { name: string };
}

export async function getDevices(): Promise<ApiResponse<DeviceStatus[]>> {
    return adminFetch('/admin/devices');
}

// ============================================
// Monitoring — Refunds
// ============================================

export interface Refund {
    id: string;
    business_id: string;
    transaction_id: string | null;
    amount: number;
    reason: string | null;
    status: 'requested' | 'succeeded' | 'failed';
    requested_by: string | null;
    processed_at: string | null;
    created_at: string;
    transactions?: { transaction_number: string; total: number; payment_method: string };
}

export async function getTenantRefunds(tenantId: string, limit = 50, offset = 0): Promise<ApiResponse<Refund[]>> {
    return adminFetch(`/admin/tenants/${tenantId}/refunds?limit=${limit}&offset=${offset}`);
}
