#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using HealthDataExportTools.Configuration;

namespace HealthDataExportTools.Integration;

/// <summary>
/// Service for managing webhooks that notify external systems of events
/// </summary>
public sealed class WebhookService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<WebhookService> _logger;
    private readonly List<Webhook> _registeredWebhooks;
    private readonly ReaderWriterLockSlim _webhooksLock;
    private readonly WebhookOptions _options;

    public WebhookService(HttpClient httpClient, ILogger<WebhookService> logger, IOptions<WebhookOptions>? options = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _registeredWebhooks = new List<Webhook>();
        _webhooksLock = new ReaderWriterLockSlim();

        // Load configuration options (fallback to defaults if not provided)
        _options = options?.Value ?? new WebhookOptions();

        // Apply timeout setting from options to the HttpClient
        // This does not change existing behaviour if the caller already configured the client.
        _httpClient.Timeout = _options.Timeout;
    }

    /// <summary>
    /// Register a new webhook
    /// </summary>
    public void RegisterWebhook(string url, string eventType, bool isActive = true)
    {
        if (string.IsNullOrEmpty(url))
            throw new ArgumentException("Webhook URL cannot be empty", nameof(url));

        _webhooksLock.EnterWriteLock();
        try
        {
            var webhook = new Webhook
            {
                Id = Guid.NewGuid().ToString(),
                Url = url,
                EventType = eventType,
                IsActive = isActive,
                CreatedAt = DateTime.UtcNow
            };

            _registeredWebhooks.Add(webhook);
            _logger.LogInformation("Webhook registered: {EventType} -> {Url}", eventType, url);
        }
        finally
        {
            _webhooksLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Unregister a webhook
    /// </summary>
    public bool UnregisterWebhook(string webhookId)
    {
        _webhooksLock.EnterWriteLock();
        try
        {
            var webhook = _registeredWebhooks.FirstOrDefault(w => w.Id == webhookId);
            if (webhook is not null)
            {
                _registeredWebhooks.Remove(webhook);
                _logger.LogInformation("Webhook unregistered: {Id}", webhookId);
                return true;
            }
            return false;
        }
        finally
        {
            _webhooksLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Trigger webhooks for a specific event
    /// </summary>
    /// <param name="eventType">Matched case-insensitively against the event type of each registered webhook</param>
    /// <param name="payload">Serialized into the <c>payload</c> field of the request body</param>
    /// <param name="cancellationToken">Cancels pending HTTP calls and retry back-off delays. Cancellation is rethrown as <see cref="OperationCanceledException"/>.</param>
    public async Task TriggerWebhooksAsync(string eventType, object payload, CancellationToken cancellationToken = default)
    {
        // Snapshot the applicable webhooks under the lock, then release it before any awaits.
        // ReaderWriterLockSlim has thread affinity and must not be held across await points,
        // and holding it would block RegisterWebhook/UnregisterWebhook for the whole retry window.
        List<Webhook> applicableWebhooks;
        _webhooksLock.EnterReadLock();
        try
        {
            applicableWebhooks = _registeredWebhooks
                .Where(w => w.IsActive && w.EventType.Equals(eventType, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        finally
        {
            _webhooksLock.ExitReadLock();
        }

        if (applicableWebhooks.Count == 0)
        {
            _logger.LogDebug("No webhooks registered for event: {EventType}", eventType);
            return;
        }

        _logger.LogInformation("Triggering {Count} webhooks for event: {EventType}",
            applicableWebhooks.Count, eventType);

        var tasks = applicableWebhooks.Select(wh => InvokeWebhookAsync(wh, eventType, payload, cancellationToken)).ToList();

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error triggering webhooks");
        }
    }

    /// <summary>
    /// Invoke a single webhook
    /// </summary>
    private async Task InvokeWebhookAsync(Webhook webhook, string eventType, object payload, CancellationToken cancellationToken)
    {
        int attempt = 0;
        while (true)
        {
            try
            {
                var request = new WebhookRequest
                {
                    EventType = eventType,
                    Timestamp = DateTime.UtcNow,
                    Payload = payload,
                    RetryCount = attempt
                };

                var json = JsonSerializer.Serialize(request);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                _logger.LogDebug("Invoking webhook: {Url} for event: {EventType}", webhook.Url, eventType);

                using var response = await _httpClient.PostAsync(webhook.Url, content, cancellationToken).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    webhook.LastInvokedAt = DateTime.UtcNow;
                    webhook.RecordSuccess();
                    _logger.LogDebug("Webhook invoked successfully: {Url}", webhook.Url);
                    return;
                }
                else
                {
                    webhook.RecordFailure();
                    _logger.LogWarning("Webhook invocation failed with status {Status}: {Url}",
                        response.StatusCode, webhook.Url);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                webhook.RecordFailure();
                _logger.LogError(ex, "Error invoking webhook: {Url}", webhook.Url);
            }

            attempt++;

            if (attempt > _options.MaxRetryAttempts)
            {
                _logger.LogError("Maximum retry attempts ({MaxAttempts}) reached for webhook {Url}", _options.MaxRetryAttempts, webhook.Url);
                return;
            }

            // Simple exponential back‑off based on attempt count
            var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt));
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Get all registered webhooks
    /// </summary>
    public List<Webhook> GetRegisteredWebhooks()
    {
        _webhooksLock.EnterReadLock();
        try
        {
            return _registeredWebhooks.ToList();
        }
        finally
        {
            _webhooksLock.ExitReadLock();
        }
    }

    /// <summary>
    /// Enable or disable a webhook
    /// </summary>
    public bool SetWebhookActive(string webhookId, bool isActive)
    {
        _webhooksLock.EnterWriteLock();
        try
        {
            var webhook = _registeredWebhooks.FirstOrDefault(w => w.Id == webhookId);
            if (webhook is not null)
            {
                webhook.IsActive = isActive;
                _logger.LogInformation("Webhook {Id} is now {State}",
                    webhookId, isActive ? "active" : "inactive");
                return true;
            }
            return false;
        }
        finally
        {
            _webhooksLock.ExitWriteLock();
        }
    }
}

/// <summary>
/// Webhook registration
/// </summary>
public sealed class Webhook
{
    public string Id { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastInvokedAt { get; set; }

    private int _successCount;
    private int _failureCount;

    /// <summary>
    /// Number of successful invocations. Safe to read while invocations are in flight.
    /// </summary>
    public int SuccessCount
    {
        get => Volatile.Read(ref _successCount);
        set => Volatile.Write(ref _successCount, value);
    }

    /// <summary>
    /// Number of failed invocations (non-success status or exception). Safe to read while invocations are in flight.
    /// </summary>
    public int FailureCount
    {
        get => Volatile.Read(ref _failureCount);
        set => Volatile.Write(ref _failureCount, value);
    }

    internal void RecordSuccess() => Interlocked.Increment(ref _successCount);

    internal void RecordFailure() => Interlocked.Increment(ref _failureCount);
}

/// <summary>
/// Webhook request body
/// </summary>
public sealed class WebhookRequest
{
    [JsonPropertyName("eventType")]
    public string EventType { get; set; } = string.Empty;

    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; }

    [JsonPropertyName("payload")]
    public object? Payload { get; set; }

    [JsonPropertyName("retryCount")]
    public int RetryCount { get; set; }
}
