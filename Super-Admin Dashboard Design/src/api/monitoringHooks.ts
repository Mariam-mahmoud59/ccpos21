/**
 * Monitoring Hooks
 * 
 * Polling-based hooks for the Super Admin Dashboard.
 * All data flows through admin-api — no direct Supabase calls.
 */

import { useState, useEffect, useCallback, useRef } from 'react';
import {
    getKpis,
    getActivity,
    getDevices,
    KpiData,
    ActivityEvent,
    DeviceStatus,
} from './adminClient';

// ============================================
// useKpis — Poll every 60s
// ============================================

export function useKpis(intervalMs = 60_000) {
    const [data, setData] = useState<KpiData | null>(null);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);

    const fetchKpis = useCallback(async () => {
        const response = await getKpis();
        if (response.success && response.data) {
            setData(response.data);
            setError(null);
        } else {
            setError(response.error?.message || 'Failed to fetch KPIs');
        }
        setLoading(false);
    }, []);

    useEffect(() => {
        fetchKpis();
        const timer = setInterval(fetchKpis, intervalMs);
        return () => clearInterval(timer);
    }, [fetchKpis, intervalMs]);

    return { data, loading, error, refetch: fetchKpis };
}

// ============================================
// useActivityFeed — Poll every 5s with dedup
// ============================================

export function useActivityFeed(intervalMs = 5_000, maxItems = 100) {
    const [events, setEvents] = useState<ActivityEvent[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);
    const seenIds = useRef<Set<string>>(new Set());
    const lastTimestamp = useRef<string | null>(null);

    // Initial load: fetch recent events
    const fetchInitial = useCallback(async () => {
        const response = await getActivity({ limit: maxItems });
        if (response.success && response.data) {
            setEvents(response.data);
            for (const ev of response.data) {
                seenIds.current.add(ev.id);
            }
            if (response.data.length > 0) {
                lastTimestamp.current = response.data[0].created_at;
            }
            setError(null);
        } else {
            setError(response.error?.message || 'Failed to fetch activity');
        }
        setLoading(false);
    }, [maxItems]);

    // Poll for new events since last timestamp
    const pollNew = useCallback(async () => {
        if (!lastTimestamp.current) return;

        const response = await getActivity({ since: lastTimestamp.current, limit: 50 });
        if (response.success && response.data && response.data.length > 0) {
            const newEvents = response.data.filter(ev => !seenIds.current.has(ev.id));
            if (newEvents.length > 0) {
                for (const ev of newEvents) {
                    seenIds.current.add(ev.id);
                }
                setEvents(prev => [...newEvents, ...prev].slice(0, maxItems));
                lastTimestamp.current = newEvents[0].created_at;
            }
        }
    }, [maxItems]);

    useEffect(() => {
        fetchInitial();
        const timer = setInterval(pollNew, intervalMs);
        return () => clearInterval(timer);
    }, [fetchInitial, pollNew, intervalMs]);

    return { events, loading, error, refetch: fetchInitial };
}

// ============================================
// useDevices — Poll every 10s
// ============================================

export function useDevices(intervalMs = 10_000) {
    const [data, setData] = useState<DeviceStatus[]>([]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);

    const fetchDevices = useCallback(async () => {
        const response = await getDevices();
        if (response.success && response.data) {
            setData(response.data);
            setError(null);
        } else {
            setError(response.error?.message || 'Failed to fetch devices');
        }
        setLoading(false);
    }, []);

    useEffect(() => {
        fetchDevices();
        const timer = setInterval(fetchDevices, intervalMs);
        return () => clearInterval(timer);
    }, [fetchDevices, intervalMs]);

    const online = data.filter(d => d.is_online);
    const offline = data.filter(d => !d.is_online);

    return { data, online, offline, loading, error, refetch: fetchDevices };
}

// ============================================
// useToastAlerts — Subscribe to activity feed for error/critical events
// ============================================

export interface ToastAlert {
    id: string;
    title: string;
    severity: 'error' | 'critical';
    event_type: string;
    created_at: string;
    detail: Record<string, unknown>;
}

export function useToastAlerts(events: ActivityEvent[]) {
    const [alerts, setAlerts] = useState<ToastAlert[]>([]);
    const processedIds = useRef<Set<string>>(new Set());

    useEffect(() => {
        const newAlerts: ToastAlert[] = [];
        for (const ev of events) {
            if (
                (ev.severity === 'error' || ev.severity === 'critical') &&
                !processedIds.current.has(ev.id)
            ) {
                processedIds.current.add(ev.id);
                newAlerts.push({
                    id: ev.id,
                    title: ev.title,
                    severity: ev.severity,
                    event_type: ev.event_type,
                    created_at: ev.created_at,
                    detail: ev.detail,
                });
            }
        }
        if (newAlerts.length > 0) {
            setAlerts(prev => [...newAlerts, ...prev].slice(0, 20));
        }
    }, [events]);

    const dismissAlert = useCallback((id: string) => {
        setAlerts(prev => prev.filter(a => a.id !== id));
    }, []);

    return { alerts, dismissAlert };
}
