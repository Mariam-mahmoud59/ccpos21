import React from 'react';
import { ActivityEvent } from '../api/adminClient';
import { Tag } from './Tag';

const severityColors: Record<string, 'success' | 'warning' | 'error' | 'default'> = {
    info: 'default',
    warning: 'warning',
    error: 'error',
    critical: 'error',
};

const eventIcons: Record<string, string> = {
    'transaction.succeeded': '✅',
    'transaction.failed': '❌',
    'transaction.cancelled': '🚫',
    'transaction.pending': '⏳',
    'refund.requested': '🔄',
    'refund.succeeded': '💸',
    'refund.failed': '❌',
    'device.online': '🟢',
    'device.offline': '🔴',
    'app.error': '⚠️',
    'policy.violation': '🛡️',
};

function timeAgo(dateStr: string): string {
    const diff = Date.now() - new Date(dateStr).getTime();
    const seconds = Math.floor(diff / 1000);
    if (seconds < 60) return `${seconds}s ago`;
    const minutes = Math.floor(seconds / 60);
    if (minutes < 60) return `${minutes}m ago`;
    const hours = Math.floor(minutes / 60);
    if (hours < 24) return `${hours}h ago`;
    return `${Math.floor(hours / 24)}d ago`;
}

interface ActivityFeedProps {
    events: ActivityEvent[];
    loading: boolean;
    error: string | null;
    maxHeight?: string;
}

export function ActivityFeed({ events, loading, error, maxHeight = '400px' }: ActivityFeedProps) {
    if (loading && events.length === 0) {
        return (
            <div className="bg-card border border-border rounded-lg p-6">
                <h3 className="text-card-foreground mb-4">Recent Activity</h3>
                <div className="text-muted-foreground text-sm">Loading activity...</div>
            </div>
        );
    }

    return (
        <div className="bg-card border border-border rounded-lg p-6">
            <div className="flex items-center gap-2 mb-4">
                <h3 className="text-card-foreground">Recent Activity</h3>
                <div className="flex items-center gap-1.5">
                    <div className="w-2 h-2 bg-success rounded-full animate-pulse"></div>
                    <span className="text-xs text-success">Polling</span>
                </div>
            </div>

            {error && (
                <div className="text-destructive text-sm mb-3">{error}</div>
            )}

            <div className="space-y-2 overflow-y-auto" style={{ maxHeight }}>
                {events.length === 0 ? (
                    <div className="text-muted-foreground text-sm py-4 text-center">
                        No activity events yet
                    </div>
                ) : (
                    events.map((event) => (
                        <div
                            key={event.id}
                            className="border border-border rounded-lg p-3 bg-accent/30 hover:bg-accent/50 transition-colors"
                        >
                            <div className="flex items-start justify-between mb-1">
                                <div className="flex items-center gap-2">
                                    <span className="text-base">{eventIcons[event.event_type] || '📋'}</span>
                                    <span className="text-card-foreground text-sm font-medium">
                                        {event.title}
                                    </span>
                                </div>
                                <Tag variant={severityColors[event.severity] || 'info'}>
                                    {event.severity}
                                </Tag>
                            </div>
                            <div className="flex items-center justify-between text-xs text-muted-foreground">
                                <span>{event.event_type}</span>
                                <span>{timeAgo(event.created_at)}</span>
                            </div>
                            {event.detail && Object.keys(event.detail).length > 0 && (
                                <div className="mt-1 text-xs text-muted-foreground">
                                    {event.detail.total != null && (
                                        <span className="mr-3">{'EGP ' + Number(event.detail.total).toLocaleString()}</span>
                                    )}
                                    {event.detail.device_id != null && (
                                        <span className="mr-3">{'Device: ' + String(event.detail.device_id)}</span>
                                    )}
                                    {event.detail.failure_reason != null && (
                                        <span className="text-destructive">{String(event.detail.failure_reason)}</span>
                                    )}
                                </div>
                            )}
                        </div>
                    ))
                )}
            </div>
        </div>
    );
}
