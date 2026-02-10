import React from 'react';
import { Building2, DollarSign, Wifi, WifiOff, TrendingUp } from 'lucide-react';
import { StatCard } from './StatCard';
import { ActivityFeed } from './ActivityFeed';
import { DeviceStatusGrid } from './DeviceStatusGrid';
import { ToastContainer } from './ToastContainer';
import { useKpis, useActivityFeed, useDevices, useToastAlerts } from '../api/monitoringHooks';
import { useI18n } from '../utils/I18nContext';

export function Dashboard() {
  const { t } = useI18n();
  const { data: kpis, loading: kpisLoading } = useKpis(60_000);
  const { events, loading: activityLoading, error: activityError } = useActivityFeed(5_000);
  const { data: devices, loading: devicesLoading, error: devicesError } = useDevices(10_000);
  const { alerts, dismissAlert } = useToastAlerts(events);

  return (
    <div className="space-y-6">
      <ToastContainer alerts={alerts} onDismiss={dismissAlert} />

      {/* KPI Cards */}
      <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-4 gap-6">
        <StatCard
          title={t('total_tenants')}
          value={kpisLoading ? '—' : (kpis?.totalTenants?.toLocaleString() || '0')}
          icon={<Building2 size={24} />}
          trend={{
            value: `${kpis?.devicesOnline || 0} devices online`,
            isPositive: true,
          }}
        />
        <StatCard
          title={t('revenue_today')}
          value={kpisLoading ? '—' : `EGP ${(kpis?.revenueToday || 0).toLocaleString()}`}
          icon={<DollarSign size={24} />}
          trend={{
            value: `${kpis?.transactionsToday || 0} transactions today`,
            isPositive: true,
          }}
        />
        <StatCard
          title="Devices Online"
          value={kpisLoading ? '—' : String(kpis?.devicesOnline || 0)}
          icon={<Wifi size={24} />}
          trend={{
            value: `${kpis?.devicesOffline || 0} offline`,
            isPositive: (kpis?.devicesOffline || 0) === 0,
          }}
        />
        <StatCard
          title="Revenue (30 Days)"
          value={kpisLoading ? '—' : `EGP ${(kpis?.revenueLast30Days || 0).toLocaleString()}`}
          icon={<TrendingUp size={24} />}
          trend={{
            value: `EGP ${(kpis?.revenueAllTime || 0).toLocaleString()} all-time`,
            isPositive: true,
          }}
        />
      </div>

      {/* Activity Feed + Devices Grid */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
        <ActivityFeed
          events={events}
          loading={activityLoading}
          error={activityError}
          maxHeight="400px"
        />
        <DeviceStatusGrid
          devices={devices}
          loading={devicesLoading}
          error={devicesError}
        />
      </div>

      {/* Top Tenants */}
      {kpis?.topTenants && kpis.topTenants.length > 0 && (
        <div className="bg-card border border-border rounded-lg p-6">
          <div className="flex items-center gap-2 mb-4">
            <TrendingUp className="text-primary" size={20} />
            <h3 className="text-card-foreground">Top Tenants (By Revenue)</h3>
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
            {kpis.topTenants.map((tenant, index) => (
              <div key={tenant.id} className="flex items-center gap-4 p-3 border border-border rounded-lg bg-accent/30">
                <div className="w-8 h-8 bg-primary/20 rounded-full flex items-center justify-center text-primary font-medium">
                  {index + 1}
                </div>
                <div className="flex-1 min-w-0">
                  <div className="text-card-foreground text-sm font-medium truncate">{tenant.name}</div>
                  <div className="text-sm text-muted-foreground">
                    EGP {tenant.revenue.toLocaleString()}
                  </div>
                </div>
              </div>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}
