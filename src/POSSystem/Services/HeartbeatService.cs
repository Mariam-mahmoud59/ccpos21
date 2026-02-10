using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using POSSystem.Services.Interfaces;

namespace POSSystem.Services;

/// <summary>
/// Sends periodic heartbeat signals to Supabase device_heartbeats table.
/// Implements Mariam's plan: heartbeat every 5s via RPC upsert.
/// Sends device_id, app_version, os_info, and ip_address.
/// </summary>
public class HeartbeatService : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ITenantContext _tenantContext;
    private readonly IHardwareIdService _hardwareIdService;
    private readonly string? _supabaseUrl;
    private readonly string? _supabaseKey;
    private Timer? _heartbeatTimer;
    private bool _isDisposed;
    private bool _isRunning;
    
    private string? _deviceId;
    private string? _appVersion;
    private string? _osInfo;
    private string? _ipAddress;

    public HeartbeatService(
        IConfiguration configuration,
        ITenantContext tenantContext,
        IHardwareIdService hardwareIdService)
    {
        _tenantContext = tenantContext;
        _hardwareIdService = hardwareIdService;
        _supabaseUrl = configuration["Supabase:Url"];
        _supabaseKey = configuration["Supabase:ApiKey"];

        _httpClient = new HttpClient();
        ConfigureHttpClient();
        
        // Cache device info (doesn't change during runtime)
        InitializeDeviceInfo();
    }

    private void ConfigureHttpClient()
    {
        if (!string.IsNullOrEmpty(_supabaseUrl) && !string.IsNullOrEmpty(_supabaseKey) &&
            _supabaseKey != "your-anon-key-here")
        {
            _httpClient.BaseAddress = new Uri($"{_supabaseUrl!.TrimEnd('/')}/rest/v1/");
            _httpClient.DefaultRequestHeaders.Add("apikey", _supabaseKey);
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _supabaseKey);
            _httpClient.DefaultRequestHeaders.Add("Prefer", "return=minimal");
        }
    }

    private void InitializeDeviceInfo()
    {
        try
        {
            _deviceId = _hardwareIdService.GetMachineId();
            _appVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";
            _osInfo = $"{Environment.OSVersion} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")})";
            _ipAddress = GetLocalIpAddress();
            
            Debug.WriteLine($"[Heartbeat] Device info: id={_deviceId?[..Math.Min(8, _deviceId?.Length ?? 0)]}..., version={_appVersion}, os={_osInfo}");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Heartbeat] Error initializing device info: {ex.Message}");
            _deviceId = Environment.MachineName;
            _appVersion = "1.0.0";
            _osInfo = "Windows";
        }
    }

    private static string GetLocalIpAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            var endPoint = socket.LocalEndPoint as IPEndPoint;
            return endPoint?.Address.ToString() ?? "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    /// <summary>
    /// Starts the heartbeat timer. Should be called after tenant context is established.
    /// </summary>
    public void Start()
    {
        if (_isRunning || !IsConfigured()) return;
        
        _isRunning = true;
        _heartbeatTimer = new Timer(
            _ => Task.Run(SendHeartbeatAsync),
            null,
            TimeSpan.FromSeconds(1),  // First heartbeat after 1s
            TimeSpan.FromSeconds(5)   // Then every 5s per Mariam's plan
        );
        
        Debug.WriteLine("[Heartbeat] Started (every 5s)");
    }

    /// <summary>
    /// Stops the heartbeat timer.
    /// </summary>
    public void Stop()
    {
        _isRunning = false;
        _heartbeatTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        Debug.WriteLine("[Heartbeat] Stopped");
    }

    private bool IsConfigured() =>
        !string.IsNullOrEmpty(_supabaseUrl) &&
        !string.IsNullOrEmpty(_supabaseKey) &&
        _supabaseKey != "your-anon-key-here";

    private async Task SendHeartbeatAsync()
    {
        if (_isDisposed || !_isRunning) return;
        
        try
        {
            if (!_tenantContext.IsContextValid || !_tenantContext.CurrentBusinessId.HasValue)
            {
                return; // Can't send heartbeat without business context
            }

            // Set tenant header so get_tenant_id() works server-side
            _httpClient.DefaultRequestHeaders.Remove("X-Business-Id");
            _httpClient.DefaultRequestHeaders.Add("X-Business-Id", 
                _tenantContext.CurrentBusinessId.Value.ToString());

            // Call heartbeat() RPC — SECURITY DEFINER function that:
            //   - Derives business_id from get_tenant_id() (cannot be spoofed)
            //   - Upserts into device_heartbeats (bypasses RLS)
            //   - Rate-limits (skips if last seen < 2s)
            //   - Emits device.online event on offline→online transition
            var rpcPayload = new
            {
                p_device_id = _deviceId,
                p_app_version = _appVersion,
                p_os_info = _osInfo,
                p_ip_address = _ipAddress
            };

            var json = JsonSerializer.Serialize(rpcPayload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var response = await _httpClient.PostAsync("rpc/heartbeat", content, cts.Token);

            if (!response.IsSuccessStatusCode)
            {
                var responseBody = await response.Content.ReadAsStringAsync();
                Debug.WriteLine($"[Heartbeat] Failed ({response.StatusCode}): {responseBody}");
            }
        }
        catch (TaskCanceledException)
        {
            // Timeout - normal when offline
        }
        catch (HttpRequestException)
        {
            // Network error - normal when offline
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Heartbeat] Error: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        
        _heartbeatTimer?.Dispose();
        _httpClient.Dispose();
    }
}
