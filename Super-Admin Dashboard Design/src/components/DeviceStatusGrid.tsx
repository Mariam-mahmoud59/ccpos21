import React from 'react';
import { DeviceStatus } from '../api/adminClient';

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

interface DeviceStatusGridProps {
    devices: DeviceStatus[];
    loading: boolean;
    error: string | null;
}

export function DeviceStatusGrid({ devices, loading, error }: DeviceStatusGridProps) {
    if (loading && devices.length === 0) {
        return (
            <div className="bg-card border border-border rounded-lg p-6">
                <h3 className="text-card-foreground mb-4">Device Status</h3>
                <div className="text-muted-foreground text-sm">Loading devices...</div>
            </div>
        );
    }

    const online = devices.filter(d => d.is_online);
    const offline = devices.filter(d => !d.is_online);

    return (
        <div className="bg-card border border-border rounded-lg p-6">
            <div className="flex items-center justify-between mb-4">
                <h3 className="text-card-foreground">Device Status</h3>
                <div className="flex items-center gap-3 text-xs">
                    <span className="flex items-center gap-1">
                        <span className="w-2 h-2 bg-success rounded-full"></span>
                        {online.length} online
                    </span>
                    <span className="flex items-center gap-1">
                        <span className="w-2 h-2 bg-destructive rounded-full"></span>
                        {offline.length} offline
                    </span>
                </div>
            </div>

            {error && (
                <div className="text-destructive text-sm mb-3">{error}</div>
            )}

            {devices.length === 0 ? (
                <div className="text-muted-foreground text-sm py-4 text-center">
                    No devices registered
                </div>
            ) : (
                <div className="space-y-2 max-h-80 overflow-y-auto">
                    {devices.map(device => (
                        <div
                            key={device.id}
                            className="flex items-center justify-between border border-border rounded-lg p-3 bg-accent/30"
                        >
                            <div className="flex items-center gap-3">
                                <span className={`w-2.5 h-2.5 rounded-full ${device.is_online ? 'bg-success' : 'bg-destructive'}`}></span>
                                <div>
                                    <div className="text-card-foreground text-sm font-medium">
                                        {device.device_id}
                                    </div>
                                    <div className="text-xs text-muted-foreground">
                                        {device.businesses?.name || device.business_id.substring(0, 8)}
                                    </div>
                                </div>
                            </div>
                            <div className="text-right">
                                <div className={`text-xs font-medium ${device.is_online ? 'text-success' : 'text-destructive'}`}>
                                    {device.is_online ? 'Online' : 'Offline'}
                                </div>
                                <div className="text-xs text-muted-foreground">
                                    {timeAgo(device.last_seen_at)}
                                </div>
                                {device.app_version && (
                                    <div className="text-xs text-muted-foreground">
                                        v{device.app_version}
                                    </div>
                                )}
                            </div>
                        </div>
                    ))}
                </div>
            )}
        </div>
    );
}
