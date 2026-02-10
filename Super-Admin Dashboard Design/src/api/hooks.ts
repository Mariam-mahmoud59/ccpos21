/**
 * React hooks for Admin API data fetching
 * 
 * Custom hooks for fetching and managing data from the Thin Admin API.
 * Uses React state for simplicity - can be replaced with React Query for caching.
 */

import { useState, useEffect, useCallback } from 'react';
import {
    getAdminMe,
    getOverview,
    getTenants,
    getTenantById,
    getAuditLogs,
    getSettings,
    suspendTenant,
    activateTenant,
    updateSetting,
    AdminProfile,
    OverviewData,
    Tenant,
    TenantDetail,
    AuditLog,
    SettingsMap,
    GetAuditLogsParams,
} from './adminClient';

// ============================================
// useAdminMe - Current admin profile
// ============================================

export function useAdminMe() {
    const [data, setData] = useState<AdminProfile | null>(null);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);

    const refetch = useCallback(async () => {
        setLoading(true);
        setError(null);
        const response = await getAdminMe();
        if (response.success && response.data) {
            setData(response.data);
        } else {
            setError(response.error?.message || 'Failed to fetch admin profile');
        }
        setLoading(false);
    }, []);

    useEffect(() => {
        refetch();
    }, [refetch]);

    return { data, loading, error, refetch };
}

// ============================================
// useOverview - Global KPIs
// ============================================

export function useOverview() {
    const [data, setData] = useState<OverviewData | null>(null);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);

    const refetch = useCallback(async () => {
        setLoading(true);
        setError(null);
        const response = await getOverview();
        if (response.success && response.data) {
            setData(response.data);
        } else {
            setError(response.error?.message || 'Failed to fetch overview');
        }
        setLoading(false);
    }, []);

    useEffect(() => {
        refetch();
    }, [refetch]);

    return { data, loading, error, refetch };
}

// ============================================
// useTenants - List all tenants
// ============================================

export function useTenants() {
    const [data, setData] = useState<Tenant[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);

    const refetch = useCallback(async () => {
        setLoading(true);
        setError(null);
        const response = await getTenants();
        if (response.success && response.data) {
            setData(response.data);
        } else {
            setError(response.error?.message || 'Failed to fetch tenants');
        }
        setLoading(false);
    }, []);

    useEffect(() => {
        refetch();
    }, [refetch]);

    return { data, loading, error, refetch };
}

// ============================================
// useTenant - Single tenant detail
// ============================================

export function useTenant(id: string | null) {
    const [data, setData] = useState<TenantDetail | null>(null);
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const refetch = useCallback(async () => {
        if (!id) return;
        setLoading(true);
        setError(null);
        const response = await getTenantById(id);
        if (response.success && response.data) {
            setData(response.data);
        } else {
            setError(response.error?.message || 'Failed to fetch tenant');
        }
        setLoading(false);
    }, [id]);

    useEffect(() => {
        refetch();
    }, [refetch]);

    return { data, loading, error, refetch };
}

// ============================================
// Tenant Mutations
// ============================================

export function useSuspendTenant() {
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const suspend = useCallback(async (id: string, reason?: string) => {
        setLoading(true);
        setError(null);
        const response = await suspendTenant(id, reason);
        setLoading(false);
        if (!response.success) {
            setError(response.error?.message || 'Failed to suspend tenant');
            return null;
        }
        return response.data;
    }, []);

    return { suspend, loading, error };
}

export function useActivateTenant() {
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const activate = useCallback(async (id: string) => {
        setLoading(true);
        setError(null);
        const response = await activateTenant(id);
        setLoading(false);
        if (!response.success) {
            setError(response.error?.message || 'Failed to activate tenant');
            return null;
        }
        return response.data;
    }, []);

    return { activate, loading, error };
}

// ============================================
// useAuditLogs - View audit logs
// ============================================

export function useAuditLogs(params: GetAuditLogsParams = {}) {
    const [data, setData] = useState<AuditLog[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);

    const refetch = useCallback(async () => {
        setLoading(true);
        setError(null);
        const response = await getAuditLogs(params);
        if (response.success && response.data) {
            setData(response.data);
        } else {
            setError(response.error?.message || 'Failed to fetch audit logs');
        }
        setLoading(false);
    }, [params.limit, params.offset, params.action, params.targetType]);

    useEffect(() => {
        refetch();
    }, [refetch]);

    return { data, loading, error, refetch };
}

// ============================================
// useSettings - Global settings
// ============================================

export function useSettings() {
    const [data, setData] = useState<SettingsMap>({});
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);

    const refetch = useCallback(async () => {
        setLoading(true);
        setError(null);
        const response = await getSettings();
        if (response.success && response.data) {
            setData(response.data);
        } else {
            setError(response.error?.message || 'Failed to fetch settings');
        }
        setLoading(false);
    }, []);

    useEffect(() => {
        refetch();
    }, [refetch]);

    return { data, loading, error, refetch };
}

export function useUpdateSetting() {
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const update = useCallback(async (key: string, value: unknown) => {
        setLoading(true);
        setError(null);
        const response = await updateSetting(key, value);
        setLoading(false);
        if (!response.success) {
            setError(response.error?.message || 'Failed to update setting');
            return false;
        }
        return true;
    }, []);

    return { update, loading, error };
}
