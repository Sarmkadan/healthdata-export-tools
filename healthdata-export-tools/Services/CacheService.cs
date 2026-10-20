#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using HealthDataExportTools.Cache;

namespace HealthDataExportTools.Services;

/// <summary>
/// Service for managing cache operations with configurable TTL
/// Provides high-level caching interface for health data and analytics
/// </summary>
public sealed class CacheService
{
    private readonly ICacheProvider _cacheProvider;
    private readonly ILogger<CacheService> _logger;
    private readonly TimeSpan _defaultTtl;

    // Cache key prefixes for different data types
    private const string HealthDataKeyPrefix = "health_data_";
    private const string AnalyticsKeyPrefix = "analytics_";
    private const string ParseResultKeyPrefix = "parse_result_";

    /// <summary>
    /// Initializes a new instance of the <see cref="CacheService"/> class.
    /// </summary>
    /// <param name="cacheProvider">The underlying cache provider implementation.</param>
    /// <param name="logger">Logger for cache operation diagnostics.</param>
    /// <param name="defaultTtl">
    /// Optional default time-to-live for cached entries. Must be positive when specified.
    /// Defaults to one hour when <see langword="null"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="cacheProvider"/> or <paramref name="logger"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="defaultTtl"/> is zero or negative.
    /// </exception>
    public CacheService(
        ICacheProvider cacheProvider,
        ILogger<CacheService> logger,
        TimeSpan? defaultTtl = null)
    {
        _cacheProvider = cacheProvider ?? throw new ArgumentNullException(nameof(cacheProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        if (defaultTtl.HasValue && defaultTtl.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(defaultTtl), "TTL must be positive.");
        }

        _defaultTtl = defaultTtl ?? TimeSpan.FromHours(1);
    }

    /// <summary>
    /// Retrieve a cached value, or create and cache it when it is not found
    /// </summary>
    public async Task<T?> GetOrCreateAsync<T>(string key, Func<Task<T>> factory, TimeSpan? ttl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);

        if (ttl.HasValue && ttl.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "TTL must be positive.");
        }

        var cached = await _cacheProvider.GetAsync<T>(key).ConfigureAwait(false);
        if (cached is not null)
        {
            _logger.LogDebug("Cache hit for key: {Key}", key);
            return cached;
        }

        _logger.LogDebug("Cache miss for key: {Key}", key);
        var value = await factory().ConfigureAwait(false);
        await _cacheProvider.SetAsync(key, value, ttl ?? _defaultTtl).ConfigureAwait(false);

        return value;
    }

    /// <summary>
    /// Cache health data records with default TTL
    /// </summary>
    public async Task CacheHealthDataAsync(string key, List<HealthDataRecord> records)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(records);

        try
        {
            var cacheKey = $"{HealthDataKeyPrefix}{key}";
            await _cacheProvider.SetAsync(cacheKey, records, _defaultTtl).ConfigureAwait(false);

            _logger.LogInformation("Cached {Count} health records with key: {Key}", records.Count, cacheKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to cache health data");
        }
    }

    /// <summary>
    /// Retrieve cached health data records
    /// </summary>
    public async Task<List<HealthDataRecord>?> GetCachedHealthDataAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        try
        {
            var cacheKey = $"{HealthDataKeyPrefix}{key}";
            var cached = await _cacheProvider.GetAsync<List<HealthDataRecord>>(cacheKey).ConfigureAwait(false);

            if (cached is not null)
            {
                _logger.LogInformation("Retrieved cached health data: {Key}", cacheKey);
            }

            return cached;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve cached health data");
            return null;
        }
    }

    /// <summary>
    /// Cache analytics results
    /// </summary>
    public async Task CacheAnalyticsAsync(string key, object analyticsData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(analyticsData);

        try
        {
            var cacheKey = $"{AnalyticsKeyPrefix}{key}";
            await _cacheProvider.SetAsync(cacheKey, analyticsData, _defaultTtl).ConfigureAwait(false);

            _logger.LogInformation("Cached analytics data with key: {Key}", cacheKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to cache analytics data");
        }
    }

    /// <summary>
    /// Retrieve cached analytics
    /// </summary>
    public async Task<T?> GetCachedAnalyticsAsync<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        try
        {
            var cacheKey = $"{AnalyticsKeyPrefix}{key}";
            var cached = await _cacheProvider.GetAsync<T>(cacheKey).ConfigureAwait(false);

            if (cached is not null)
            {
                _logger.LogInformation("Retrieved cached analytics: {Key}", cacheKey);
            }

            return cached;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve cached analytics");
            return null;
        }
    }

    /// <summary>
    /// Cache file parse results
    /// </summary>
    public async Task CacheParseResultAsync(string filePath, List<HealthDataRecord> records)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(records);

        try
        {
            var fileHash = Path.GetFileName(filePath);
            var cacheKey = $"{ParseResultKeyPrefix}{fileHash}";
            await _cacheProvider.SetAsync(cacheKey, records, _defaultTtl).ConfigureAwait(false);

            _logger.LogInformation("Cached parse result for file: {File}", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to cache parse result");
        }
    }

    /// <summary>
    /// Retrieve cached parse result
    /// </summary>
    public async Task<List<HealthDataRecord>?> GetCachedParseResultAsync(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        try
        {
            var fileHash = Path.GetFileName(filePath);
            var cacheKey = $"{ParseResultKeyPrefix}{fileHash}";
            return await _cacheProvider.GetAsync<List<HealthDataRecord>>(cacheKey).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve cached parse result");
            return null;
        }
    }

    /// <summary>
    /// Clear all cache entries
    /// </summary>
    public async Task ClearAllAsync()
    {
        try
        {
            await _cacheProvider.ClearAsync().ConfigureAwait(false);
            _logger.LogInformation("Cache cleared");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clear cache");
        }
    }

    /// <summary>
    /// Clear cache entries matching a pattern
    /// </summary>
    public async Task ClearPatternAsync(string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);

        try
        {
            var keys = await _cacheProvider.GetKeysAsync().ConfigureAwait(false);
            var matchingKeys = keys.Where(k => k.Contains(pattern)).ToList();

            foreach (var key in matchingKeys)
            {
                await _cacheProvider.RemoveAsync(key).ConfigureAwait(false);
            }

            _logger.LogInformation("Cleared {Count} cache entries matching pattern: {Pattern}",
                matchingKeys.Count, pattern);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clear cache pattern");
        }
    }

    /// <summary>
    /// Get cache statistics
    /// </summary>
    public async Task<CacheStats?> GetStatsAsync()
    {
        try
        {
            return await _cacheProvider.GetStatsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get cache statistics");
            return null;
        }
    }

    /// <summary>
    /// Check if a key is cached
    /// </summary>
    public async Task<bool> IsHealthDataCachedAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        try
        {
            var cacheKey = $"{HealthDataKeyPrefix}{key}";
            return await _cacheProvider.ExistsAsync(cacheKey).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to check cache existence");
            return false;
        }
    }

    /// <summary>
    /// Remove specific cache entry
    /// </summary>
    public async Task RemoveAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        try
        {
            await _cacheProvider.RemoveAsync(key).ConfigureAwait(false);
            _logger.LogInformation("Removed cache entry: {Key}", key);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove cache entry");
        }
    }
}
