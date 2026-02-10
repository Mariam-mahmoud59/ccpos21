using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using POSSystem.Services.Interfaces;

namespace POSSystem.Services;

/// <summary>
/// Emits activity events to Supabase activity_events table.
/// Implements Mariam's plan: Desktop POS directly INSERTs app.error and policy.violation events.
/// </summary>
public class ActivityEventService : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ITenantContext _tenantContext;
    private readonly string? _supabaseUrl;
    private readonly string? _supabaseKey;
    private bool _isDisposed;

    /// <summary>
    /// Event severity levels matching Mariam's activity_events schema.
    /// </summary>
    public static class Severity
    {
        public const string Info = "info";
        public const string Warning = "warning";
        public const string Error = "error";
        public const string Critical = "critical";
    }

    /// <summary>
    /// Event types matching Mariam's plan.
    /// Desktop POS emits app.error and policy.violation directly.
    /// transaction.* and refund.* events are emitted by DB triggers on Supabase.
    /// </summary>
    public static class EventType
    {
        public const string AppError = "app.error";
        public const string PolicyViolation = "policy.violation";
    }

    public ActivityEventService(
        IConfiguration configuration,
        ITenantContext tenantContext)
    {
        _tenantContext = tenantContext;
        _supabaseUrl = configuration["Supabase:Url"];
        _supabaseKey = configuration["Supabase:ApiKey"];

        _httpClient = new HttpClient();
        ConfigureHttpClient();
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

    private bool IsConfigured() =>
        !string.IsNullOrEmpty(_supabaseUrl) &&
        !string.IsNullOrEmpty(_supabaseKey) &&
        _supabaseKey != "your-anon-key-here";

    /// <summary>
    /// Emits an activity event to Supabase activity_events table.
    /// </summary>
    /// <param name="eventType">Event type (use EventType constants)</param>
    /// <param name="severity">Severity level (use Severity constants)</param>
    /// <param name="title">Short description of the event</param>
    /// <param name="detail">Optional JSON detail object</param>
    /// <param name="actor">Who/what triggered the event (staff name, system, etc.)</param>
    public async Task EmitAsync(string eventType, string severity, string title, 
        object? detail = null, string? actor = null)
    {
        if (!IsConfigured() || _isDisposed) return;

        try
        {
            if (!_tenantContext.IsContextValid || !_tenantContext.CurrentBusinessId.HasValue)
            {
                Debug.WriteLine("[ActivityEvent] No tenant context, skipping event emission");
                return;
            }

            // Set tenant header so get_tenant_id() works server-side
            _httpClient.DefaultRequestHeaders.Remove("X-Business-Id");
            _httpClient.DefaultRequestHeaders.Add("X-Business-Id",
                _tenantContext.CurrentBusinessId.Value.ToString());

            // Call emit_activity_event() RPC — SECURITY DEFINER function that:
            //   - Derives business_id from get_tenant_id() (cannot be spoofed)
            //   - Inserts directly into activity_events (bypasses RLS)
            var rpcPayload = new
            {
                p_event_type = eventType,
                p_severity = severity,
                p_title = title,
                p_detail = detail != null ? JsonSerializer.SerializeToElement(detail) : (JsonElement?)null,
                p_actor = actor ?? _tenantContext.CurrentStaffName ?? "System"
            };

            var json = JsonSerializer.Serialize(rpcPayload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var response = await _httpClient.PostAsync("rpc/emit_activity_event", content, cts.Token);

            if (response.IsSuccessStatusCode)
            {
                Debug.WriteLine($"[ActivityEvent] ✓ Emitted: {eventType} - {title}");
            }
            else
            {
                var responseBody = await response.Content.ReadAsStringAsync();
                Debug.WriteLine($"[ActivityEvent] ✗ Failed ({response.StatusCode}): {responseBody}");
            }
        }
        catch (Exception ex)
        {
            // Never crash the POS for failed event emission
            Debug.WriteLine($"[ActivityEvent] Error emitting event: {ex.Message}");
        }
    }

    /// <summary>
    /// Convenience method for emitting app.error events.
    /// Called from global error handler.
    /// </summary>
    public async Task EmitErrorAsync(Exception exception, string? context = null)
    {
        var detail = new
        {
            exception_type = exception.GetType().Name,
            message = exception.Message,
            stack_trace = exception.StackTrace?[..Math.Min(exception.StackTrace?.Length ?? 0, 2000)],
            context = context,
            machine = Environment.MachineName,
            timestamp = DateTime.UtcNow.ToString("o")
        };

        await EmitAsync(
            EventType.AppError,
            Severity.Error,
            $"App Error: {exception.GetType().Name} - {exception.Message[..Math.Min(exception.Message.Length, 100)]}",
            detail,
            "System"
        );
    }

    /// <summary>
    /// Convenience method for emitting policy.violation events.
    /// </summary>
    public async Task EmitPolicyViolationAsync(string violationType, string description, string? actor = null)
    {
        var detail = new
        {
            violation_type = violationType,
            description = description,
            machine = Environment.MachineName,
            timestamp = DateTime.UtcNow.ToString("o")
        };

        await EmitAsync(
            EventType.PolicyViolation,
            Severity.Warning,
            $"Policy Violation: {violationType}",
            detail,
            actor
        );
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _httpClient.Dispose();
    }
}
