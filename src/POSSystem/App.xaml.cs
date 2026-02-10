using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using POSSystem.Data;
using POSSystem.Data.Interfaces;
using POSSystem.Services;
using POSSystem.Services.Interfaces;
using POSSystem.Migrations;
using POSSystem.ViewModels;
using Velopack;

namespace POSSystem;

/// <summary>
/// Application entry point with DI configuration.
/// </summary>
public partial class App : Application
{
    private IServiceProvider _serviceProvider = null!;
    private IConfiguration _configuration = null!;
    private MainWindow? _mainWindow;
    
    /// <summary>
    /// Gets the current application's service provider for DI resolution.
    /// </summary>
    public static new App Current => (App)Application.Current;
    
    /// <summary>
    /// Gets the DI service provider.
    /// </summary>
    public IServiceProvider Services => _serviceProvider;

    [STAThread]
    public static void Main(string[] args)
    {
        Debug.WriteLine("[App] === POS System Starting ===");
        
        // Velopack initialization
        try
        {
            Debug.WriteLine("[App] Initializing Velopack...");
            VelopackApp.Build().Run();
            Debug.WriteLine("[App] Velopack initialized.");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] Velopack error (ignored): {ex.Message}");
        }

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        Debug.WriteLine("[App] Application_Startup called");
        
        try
        {
            // Build configuration
            Debug.WriteLine("[App] Loading configuration...");
            _configuration = new ConfigurationBuilder()
                .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .Build();
            Debug.WriteLine("[App] Configuration loaded.");

            // Setup dependency injection
            Debug.WriteLine("[App] Configuring services...");
            var services = new ServiceCollection();
            ConfigureServices(services);
            _serviceProvider = services.BuildServiceProvider();
            Debug.WriteLine("[App] Services configured.");
            
            // Validate persisted branch context on startup
            ValidateBranchContextOnStartup();

            // Start heartbeat service (sends device status to Supabase every 5s)
            StartHeartbeatService();

            // Show main window FIRST (responsive UI)
            Debug.WriteLine("[App] Showing main window...");
            ShowMainWindow();
            Debug.WriteLine("[App] Main window shown.");
            
            // Initialize database in background (non-blocking)
            Debug.WriteLine("[App] Starting async database initialization...");
            _ = InitializeDatabaseInBackgroundAsync();

        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] FATAL ERROR in startup: {ex}");
            MessageBox.Show($"Failed to start application:\n\n{ex.Message}\n\n{ex.StackTrace}", 
                "Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>
    /// Initializes database in background without blocking UI thread.
    /// Applies pending migrations before data access.
    /// </summary>
    private async Task InitializeDatabaseInBackgroundAsync()
    {
        try
        {
            // Ensure database tables exist FIRST (critical for fresh installs)
            using (var scope = _serviceProvider.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await dbContext.Database.EnsureCreatedAsync();
                Debug.WriteLine("[App] Database schema ensured.");
            }
            
            // Apply database migrations AFTER tables exist
            await ApplyDatabaseMigrationsAsync();
            
            await Task.Run(async () =>
            {
                await InitializeDatabaseAsync();
            });
            Debug.WriteLine("[App] Database initialized (background).");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] Database init error: {ex.Message}");
            await Dispatcher.InvokeAsync(() =>
            {
                MessageBox.Show($"Database initialization error:\n{ex.Message}", 
                    "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            });
        }
    }
    
    /// <summary>
    /// Applies pending database migrations with backup and error handling.
    /// Shows error dialog and exits if migration fails.
    /// </summary>
    private async Task ApplyDatabaseMigrationsAsync()
    {
        try
        {
            var migrationService = _serviceProvider.GetService<IDatabaseMigrationService>();
            if (migrationService == null)
            {
                Debug.WriteLine("[App] ⚠️ Migration service not available");
                return;
            }

            var hasPending = await migrationService.HasPendingMigrationsAsync();
            if (!hasPending)
            {
                Debug.WriteLine("[App] ✓ Database schema is up to date");
                return;
            }

            var currentVersion = await migrationService.GetCurrentVersionAsync();
            var targetVersion = migrationService.GetTargetVersion();
            Debug.WriteLine($"[App] 🔄 Applying migrations: v{currentVersion} → v{targetVersion}");

            var success = await migrationService.ApplyPendingMigrationsAsync();
            if (success)
            {
                Debug.WriteLine("[App] ✅ All migrations applied successfully");
            }
            else
            {
                // Migration failed - show error and exit
                await Dispatcher.InvokeAsync(() =>
                {
                    MessageBox.Show(
                        "Database migration failed. The application cannot continue.\n\n" +
                        "Your data has been restored from backup.\n\n" +
                        "Please contact support if this issue persists.",
                        "Migration Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    
                    Shutdown(1);
                });
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] Migration error: {ex.Message}");
            await Dispatcher.InvokeAsync(() =>
            {
                MessageBox.Show(
                    $"Database migration error:\n\n{ex.Message}\n\n" +
                    "The application will now exit.",
                    "Migration Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                
                Shutdown(1);
            });
        }
    }
    
    /// <summary>
    /// Validates that persisted branch context was loaded correctly on startup.
    /// This ensures hardware-locked machines automatically load their branch binding.
    /// </summary>
    private void ValidateBranchContextOnStartup()
    {
        try
        {
            var tenantContext = _serviceProvider.GetService<ITenantContext>();
            if (tenantContext == null)
            {
                Debug.WriteLine("[App] ⚠️ TenantContext not available");
                return;
            }
            
            // Log current tenant state
            Debug.WriteLine($"[App] Tenant Context Status:");
            Debug.WriteLine($"  - IsContextValid: {tenantContext.IsContextValid}");
            Debug.WriteLine($"  - BusinessId: {tenantContext.CurrentBusinessId}");
            Debug.WriteLine($"  - IsBranchSelected: {tenantContext.IsBranchSelected}");
            Debug.WriteLine($"  - BranchId: {tenantContext.CurrentBranchId}");
            Debug.WriteLine($"  - BranchName: {tenantContext.CurrentBranchName}");
            Debug.WriteLine($"  - IsFullyConfigured: {tenantContext.IsFullyConfigured}");
            
            if (tenantContext.IsFullyConfigured)
            {
                Debug.WriteLine($"[App] ✅ Hardware locked to branch: {tenantContext.CurrentBranchName}");
            }
            else if (tenantContext.IsContextValid)
            {
                Debug.WriteLine("[App] ⚠️ Business context set but no branch selected (will prompt on license check)");
            }
            else
            {
                Debug.WriteLine("[App] ℹ️ No tenant context - fresh installation or cleared license");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] Error validating branch context: {ex.Message}");
        }
    }

    /// <summary>
    /// Global exception handler - shows error instead of crashing silently.
    /// </summary>
    private void Application_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Debug.WriteLine($"[App] UNHANDLED EXCEPTION: {e.Exception}");

        // Emit app.error event to Supabase (fire-and-forget, per Mariam's plan)
        try
        {
            var activityService = _serviceProvider.GetService<ActivityEventService>();
            if (activityService != null)
            {
                _ = Task.Run(() => activityService.EmitErrorAsync(e.Exception, "UnhandledException"));
            }
        }
        catch { /* Never crash the error handler */ }
        
        MessageBox.Show(
            $"An error occurred:\n\n{e.Exception.Message}\n\n{e.Exception.StackTrace}",
            "Application Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error
        );

        e.Handled = true; // Prevent crash, allow user to see the error
    }

    /// <summary>
    /// Starts the heartbeat service after tenant context is established.
    /// Per Mariam's plan: heartbeat every 5s with device info.
    /// </summary>
    private void StartHeartbeatService()
    {
        try
        {
            var heartbeatService = _serviceProvider.GetService<HeartbeatService>();
            if (heartbeatService != null)
            {
                heartbeatService.Start();
                Debug.WriteLine("[App] ✓ Heartbeat service started");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] ⚠️ Heartbeat service failed to start: {ex.Message}");
        }
    }

    private void ConfigureServices(IServiceCollection services)
    {
        // Configuration
        services.AddSingleton(_configuration);

        // HttpClient
        services.AddSingleton<HttpClient>();

        // Database - Use AppData folder to avoid permission issues in Program Files
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSSystem");
        Directory.CreateDirectory(appDataPath); // Ensure directory exists
        
        var dbPath = Path.Combine(appDataPath, "posdata.db");
        var connectionString = $"Data Source={dbPath}";
        
        Debug.WriteLine($"[App] Database path: {dbPath}");
        
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));

        // Data Services - Singleton to avoid disposed context issues with background sync
        services.AddSingleton<IDataService, SqliteDataService>();

        // Business Services
        services.AddSingleton<ILicenseService, LicenseService>();
        services.AddSingleton<IUpdateService, UpdateService>();

        // Cloud Sync Service
        services.AddSingleton<ISyncService, CloudSyncService>();

        // Settings & Auth Services (Cloud Bridge)
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddSingleton<IAuthService>(sp =>
        {
            var httpClient = sp.GetRequiredService<HttpClient>();
            var settingsService = sp.CreateScope().ServiceProvider.GetRequiredService<ISettingsService>();
            var licenseService = sp.GetRequiredService<ILicenseService>();
            return new DesktopAuthService(httpClient, _configuration, settingsService, licenseService);
        });
        
        // Realtime Service for live updates from web dashboard
        services.AddSingleton<RealtimeService>(sp => new RealtimeService(_configuration));

        // ===== HARDWARE & LICENSE SERVICES =====
        services.AddSingleton<IHardwareIdService, HardwareIdService>();
        
        // TenantContext must be registered before LicenseManager (dependency)
        services.AddSingleton<ITenantContext, TenantContext>();
        services.AddSingleton<ILicenseManager, LicenseManager>();

        // ===== DOCUMENT GENERATION SERVICES =====
        // Thermal Receipt Service (ESCPOS_NET - prints to debug in dev mode)
        services.AddSingleton<IThermalReceiptService, ThermalReceiptService>();
        
        // PDF Invoice Service (QuestPDF - adds watermark in dev mode)
        services.AddSingleton<IPdfInvoiceService, PdfInvoiceService>();
        
        // Document Service Facade (coordinates thermal + PDF + ETA QR)
        services.AddSingleton<IDocumentService, DocumentService>();
        
        // System Health Service (diagnostics for dev overlay)
        services.AddSingleton<ISystemHealthService, SystemHealthService>();
        
        // Email Service (admin notifications)
        services.AddSingleton<IEmailService, EmailService>();
        
        // Payment Service (Stripe for card payments)
        services.AddSingleton<IPaymentService, StripePaymentService>();
        
        // Audit Service (activity logging)
        services.AddSingleton<IAuditService, AuditService>();
        
        // Database Migration Service (versioned schema updates)
        services.AddSingleton<IDatabaseMigrationService, DatabaseMigrationService>();
        
        // Permission Service (centralized RBAC permission checks)
        services.AddSingleton<IPermissionService, PermissionService>();
        
        // Image Service (product image storage)
        services.AddSingleton<IImageService, ImageService>();

        // ===== MARIAM'S PLAN: MONITORING SERVICES =====
        // Heartbeat Service (device online/offline status to Supabase every 5s)
        services.AddSingleton<HeartbeatService>();
        
        // Activity Event Service (app.error and policy.violation events to Supabase)
        services.AddSingleton<ActivityEventService>();


        // ViewModels
        services.AddTransient<LicenseViewModel>(sp =>
            new LicenseViewModel(
                sp.GetRequiredService<ILicenseService>(),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILicenseManager>()
            ));
        services.AddTransient<LoginViewModel>(sp =>
            new LoginViewModel(
                sp.GetRequiredService<ILicenseService>(),
                _configuration["Stripe:CheckoutUrl"]
            ));
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<InventoryViewModel>();
        services.AddTransient<ReportsViewModel>();
        services.AddTransient<StoreSettingsViewModel>(sp => 
            new StoreSettingsViewModel(
                sp.GetRequiredService<AppDbContext>(),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetService<ISyncService>()
            ));
        services.AddTransient<MainViewModel>();
        services.AddTransient<StaffManagementViewModel>();
        services.AddTransient<CustomerManagementViewModel>();
        services.AddTransient<RefundViewModel>();
    }

    private async System.Threading.Tasks.Task InitializeDatabaseAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dataService.InitializeDatabaseAsync();

#if DEBUG
        // Seed sample products in debug mode (only if DB is COMPLETELY empty)
        Debug.WriteLine("[App] Checking if database needs seeding...");
        await DataSeeder.SeedIfEmptyAsync(dataService, dbContext);
#endif
    }

    private void ShowMainWindow()
    {
        Debug.WriteLine("[App] Step 1: Creating MainViewModel...");
        var mainViewModel = _serviceProvider.GetRequiredService<MainViewModel>();
        
        Debug.WriteLine("[App] Step 2: Creating LicenseViewModel...");
        var licenseViewModel = _serviceProvider.GetRequiredService<LicenseViewModel>();

        Debug.WriteLine("[App] Step 3: Setting initial view to LicenseViewModel...");
        mainViewModel.SetCurrentView(licenseViewModel);

        // Handle successful license verification
        licenseViewModel.LicenseVerified += async (s, e) =>
        {
            Debug.WriteLine("[App] LicenseVerified event fired! Transitioning to dashboard...");
            await ShowDashboardAsync(mainViewModel);
        };

        // Handle logout from dashboard
        mainViewModel.LogoutRequested += (s, e) =>
        {
            Debug.WriteLine("[App] LogoutRequested event fired...");
            var newLicenseVm = _serviceProvider.GetRequiredService<LicenseViewModel>();
            newLicenseVm.LicenseVerified += async (s2, e2) => await ShowDashboardAsync(mainViewModel);
            mainViewModel.SetCurrentView(newLicenseVm);
            _ = newLicenseVm.CheckLicenseCommand.ExecuteAsync(null);
        };

        Debug.WriteLine("[App] Step 4: Creating MainWindow...");
        _mainWindow = new MainWindow();
        
        Debug.WriteLine("[App] Step 5: Setting MainWindow.DataContext...");
        _mainWindow.SetViewModel(mainViewModel);
        
        Debug.WriteLine("[App] Step 6: Setting Application.Current.MainWindow...");
        Application.Current.MainWindow = _mainWindow;
        
        Debug.WriteLine("[App] Step 7: Showing MainWindow...");
        _mainWindow.Show();

        Debug.WriteLine("[App] Step 8: Starting license verification...");
        _ = licenseViewModel.CheckLicenseCommand.ExecuteAsync(null);
        
        Debug.WriteLine("[App] MainWindow initialization complete.");
    }

    private async System.Threading.Tasks.Task ShowDashboardAsync(MainViewModel mainViewModel)
    {
        Debug.WriteLine("[App] ShowDashboardAsync called...");
        
        try
        {
            Debug.WriteLine("[App] Creating DashboardViewModel...");
            var dashboardViewModel = _serviceProvider.GetRequiredService<DashboardViewModel>();
            
            // Wire up navigation to other views
            dashboardViewModel.NavigationRequested += (s, viewName) =>
            {
                Debug.WriteLine($"[App] Navigation requested: {viewName}");
                NavigateToView(mainViewModel, viewName, dashboardViewModel);
            };
            
            Debug.WriteLine("[App] Setting dashboard as current view...");
            mainViewModel.SetCurrentView(dashboardViewModel);
            
            Debug.WriteLine("[App] Initializing dashboard data...");
            await dashboardViewModel.InitializeAsync();
            
            Debug.WriteLine("[App] Dashboard transition complete!");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] ERROR in ShowDashboardAsync: {ex}");
            MessageBox.Show($"Failed to load dashboard:\n\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void NavigateToView(MainViewModel mainViewModel, string viewName, DashboardViewModel dashboardViewModel)
    {
        try
        {
            ObservableObject? viewModel = null;
            
            if (viewName == "Inventory")
            {
                var inv = _serviceProvider.GetRequiredService<InventoryViewModel>();
                inv.NavigationRequested += (s, v) => NavigateToView(mainViewModel, v, dashboardViewModel);
                _ = inv.InitializeAsync();
                viewModel = inv;
            }
            else if (viewName == "Reports")
            {
                var rep = _serviceProvider.GetRequiredService<ReportsViewModel>();
                rep.NavigationRequested += (s, v) => NavigateToView(mainViewModel, v, dashboardViewModel);
                _ = rep.InitializeAsync();
                viewModel = rep;
            }
            else if (viewName == "Settings")
            {
                var set = _serviceProvider.GetRequiredService<StoreSettingsViewModel>();
                set.NavigationRequested += (s, v) => NavigateToView(mainViewModel, v, dashboardViewModel);
                _ = set.InitializeAsync();
                viewModel = set;
            }
            else if (viewName == "Staff")
            {
                var staff = _serviceProvider.GetRequiredService<StaffManagementViewModel>();
                staff.NavigationRequested += (s, v) => NavigateToView(mainViewModel, v, dashboardViewModel);
                _ = staff.InitializeAsync();
                viewModel = staff;
            }
            else if (viewName == "Customers")
            {
                var cust = _serviceProvider.GetRequiredService<CustomerManagementViewModel>();
                cust.NavigationRequested += (s, v) => NavigateToView(mainViewModel, v, dashboardViewModel);
                _ = cust.InitializeAsync();
                viewModel = cust;
            }
            else if (viewName == "Refund")
            {
                var refund = _serviceProvider.GetRequiredService<RefundViewModel>();
                refund.NavigationRequested += (s, v) => NavigateToView(mainViewModel, v, dashboardViewModel);
                _ = refund.InitializeAsync();
                viewModel = refund;
            }
            else if (viewName == "Dashboard")
            {
                viewModel = dashboardViewModel;
            }

            if (viewModel != null)
            {
                mainViewModel.SetCurrentView(viewModel!);
                Debug.WriteLine($"[App] Navigated to: {viewName}");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[App] Navigation error: {ex.Message}");
            MessageBox.Show($"Navigation error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Debug.WriteLine("[App] OnExit called, disposing services...");
        
        // Dispose sync service
        if (_serviceProvider?.GetService<ISyncService>() is IDisposable disposable)
        {
            disposable.Dispose();
        }
        
        Debug.WriteLine("[App] Shutdown complete.");
        base.OnExit(e);
    }
}
