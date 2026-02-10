import React, { useEffect } from 'react';
import { ToastAlert } from '../api/monitoringHooks';

interface ToastContainerProps {
    alerts: ToastAlert[];
    onDismiss: (id: string) => void;
}

export function ToastContainer({ alerts, onDismiss }: ToastContainerProps) {
    return (
        <div className="fixed top-4 right-4 z-50 space-y-2 max-w-sm">
            {alerts.slice(0, 5).map(alert => (
                <Toast key={alert.id} alert={alert} onDismiss={onDismiss} />
            ))}
        </div>
    );
}

function Toast({ alert, onDismiss }: { alert: ToastAlert; onDismiss: (id: string) => void }) {
    useEffect(() => {
        const timer = setTimeout(() => onDismiss(alert.id), 8000);
        return () => clearTimeout(timer);
    }, [alert.id, onDismiss]);

    const bgColor = alert.severity === 'critical'
        ? 'bg-destructive/90 border-destructive'
        : 'bg-orange-600/90 border-orange-500';

    return (
        <div
            className={`${bgColor} border rounded-lg p-4 text-white shadow-lg animate-in slide-in-from-right`}
            role="alert"
        >
            <div className="flex items-start justify-between gap-2">
                <div>
                    <div className="font-medium text-sm">
                        {alert.severity === 'critical' ? '🚨' : '⚠️'} {alert.title}
                    </div>
                    <div className="text-xs opacity-80 mt-1">
                        {alert.event_type}
                    </div>
                </div>
                <button
                    onClick={() => onDismiss(alert.id)}
                    className="text-white/70 hover:text-white text-lg leading-none"
                    aria-label="Dismiss"
                >
                    ×
                </button>
            </div>
        </div>
    );
}
