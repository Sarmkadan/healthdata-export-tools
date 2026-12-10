#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace HealthDataExportTools.Interceptors;

/// <summary>
/// Rate limiter to control the rate of operations
/// Uses token bucket algorithm for fairness and burst handling
/// </summary>
public sealed class RateLimiter
{
    private readonly Dictionary<string, TokenBucket> _buckets;
    private readonly ReaderWriterLockSlim _bucketsLock;
    private readonly ILogger<RateLimiter> _logger;
    private readonly int _defaultCapacity;
    private readonly int _refillRate; // tokens per second

    public RateLimiter(
        ILogger<RateLimiter> logger,
        int defaultCapacity = 100,
        int refillRate = 10)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _buckets = new Dictionary<string, TokenBucket>();
        _bucketsLock = new ReaderWriterLockSlim();
        _defaultCapacity = defaultCapacity;
        _refillRate = refillRate;
    }

    /// <summary>
    /// Try to acquire tokens for an operation
    /// Returns true if operation is allowed, false if rate limit exceeded
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tokensRequired"/> is zero or negative.</exception>
    public bool TryAcquire(string identifier, int tokensRequired = 1)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tokensRequired);

        if (string.IsNullOrEmpty(identifier))
            return false;

        _bucketsLock.EnterUpgradeableReadLock();
        try
        {
            if (!_buckets.TryGetValue(identifier, out var bucket))
            {
                _bucketsLock.EnterWriteLock();
                try
                {
                    bucket = new TokenBucket(_defaultCapacity, _refillRate);
                    _buckets[identifier] = bucket;
                }
                finally
                {
                    _bucketsLock.ExitWriteLock();
                }
            }

            // TryConsume refills and consumes under a single bucket lock, so concurrent callers cannot both spend the same tokens.
            if (bucket.TryConsume(tokensRequired))
            {
                _logger.LogDebug(
                    "Rate limit acquired for {Identifier}: {Tokens} tokens (remaining: {Remaining})",
                    identifier, tokensRequired, bucket.CurrentTokens);
                return true;
            }

            _logger.LogWarning(
                "Rate limit exceeded for {Identifier}: {Tokens} tokens requested, only {Available} available",
                identifier, tokensRequired, bucket.CurrentTokens);
            return false;
        }
        finally
        {
            _bucketsLock.ExitUpgradeableReadLock();
        }
    }

    /// <summary>
    /// Acquire tokens asynchronously, waiting if necessary
    /// </summary>
    /// <param name="maxWait">Maximum time to wait before giving up. Defaults to 30 seconds.</param>
    /// <param name="cancellationToken">Cancels the wait; throws <see cref="OperationCanceledException"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tokensRequired"/> is zero, negative, or greater than the default capacity (it could never be granted).</exception>
    /// <exception cref="InvalidOperationException">The tokens were not granted within <paramref name="maxWait"/>.</exception>
    public async Task AcquireAsync(
        string identifier,
        int tokensRequired = 1,
        TimeSpan? maxWait = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tokensRequired);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tokensRequired, _defaultCapacity);

        maxWait ??= TimeSpan.FromSeconds(30);
        var deadline = DateTime.UtcNow.Add(maxWait.Value);

        while (DateTime.UtcNow < deadline)
        {
            if (TryAcquire(identifier, tokensRequired))
                return;

            await Task.Delay(100, cancellationToken).ConfigureAwait(false); // Wait before retrying
        }

        throw new InvalidOperationException($"Rate limit timeout for {identifier}");
    }

    /// <summary>
    /// Get current rate limit status for an identifier
    /// </summary>
    public RateLimitStatus GetStatus(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);

        _bucketsLock.EnterReadLock();
        try
        {
            if (_buckets.TryGetValue(identifier, out var bucket))
            {
                bucket.Refill();
                return new RateLimitStatus
                {
                    Identifier = identifier,
                    CurrentTokens = bucket.CurrentTokens,
                    MaxTokens = bucket.Capacity,
                    RefillRate = bucket.RefillRate,
                    IsRateLimited = !bucket.HasTokens(1)
                };
            }

            return new RateLimitStatus
            {
                Identifier = identifier,
                CurrentTokens = _defaultCapacity,
                MaxTokens = _defaultCapacity,
                RefillRate = _refillRate,
                IsRateLimited = false
            };
        }
        finally
        {
            _bucketsLock.ExitReadLock();
        }
    }

    /// <summary>
    /// Reset rate limit for an identifier
    /// </summary>
    public void Reset(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);

        _bucketsLock.EnterWriteLock();
        try
        {
            if (_buckets.Remove(identifier))
            {
                _logger.LogInformation("Rate limit reset for: {Identifier}", identifier);
            }
        }
        finally
        {
            _bucketsLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Clear all rate limits
    /// </summary>
    public void ClearAll()
    {
        _bucketsLock.EnterWriteLock();
        try
        {
            _buckets.Clear();
            _logger.LogInformation("All rate limits cleared");
        }
        finally
        {
            _bucketsLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Token bucket for rate limiting
    /// </summary>
    private class TokenBucket
    {
        public int Capacity { get; }
        public int RefillRate { get; }
        public double CurrentTokens { get; private set; }
        private readonly System.Diagnostics.Stopwatch _stopwatch;
        private TimeSpan _lastRefillElapsed;
        private readonly object _sync = new object(); // ensures thread‑safe mutation of token state

        public TokenBucket(int capacity, int refillRate)
        {
            Capacity = capacity;
            RefillRate = refillRate;
            CurrentTokens = capacity;
            _stopwatch = System.Diagnostics.Stopwatch.StartNew();
            _lastRefillElapsed = TimeSpan.Zero;
        }

        // Refill updates token count based on elapsed time. Guarded by _sync to avoid race conditions.
        public void Refill()
        {
            lock (_sync)
            {
                var nowElapsed = _stopwatch.Elapsed;
                var timeSinceLastRefill = (nowElapsed - _lastRefillElapsed).TotalSeconds;
                var tokensToAdd = timeSinceLastRefill * RefillRate;

                CurrentTokens = Math.Min(Capacity, CurrentTokens + tokensToAdd);
                _lastRefillElapsed = nowElapsed;
            }
        }

        // Checks token availability under lock to get a consistent view.
        public bool HasTokens(int required) => 
            // Simple read is safe because CurrentTokens is only mutated inside lock,
            // but we still acquire the lock to guarantee visibility.
            GetCurrentTokens() >= required;

        // Refills and consumes under one lock: the check and the decrement are atomic, so tokens never go negative.
        public bool TryConsume(int amount)
        {
            lock (_sync)
            {
                Refill();

                if (CurrentTokens < amount)
                    return false;

                CurrentTokens -= amount;
                return true;
            }
        }

        // Helper to read CurrentTokens under lock for consistency.
        private double GetCurrentTokens()
        {
            lock (_sync)
            {
                return CurrentTokens;
            }
        }
    }
}

/// <summary>
/// Rate limit status information
/// </summary>
public sealed class RateLimitStatus
{
    public string Identifier { get; set; } = string.Empty;
    public double CurrentTokens { get; set; }
    public int MaxTokens { get; set; }
    public int RefillRate { get; set; }
    public bool IsRateLimited { get; set; }

    public double GetUsagePercentage() => (CurrentTokens / MaxTokens) * 100;

    /// <summary>
    /// Returns a concise, informative string representation of this rate limit status.
    /// </summary>
    public override string ToString()
        => $"RateLimitStatus {{ Identifier = {Identifier}, CurrentTokens = {CurrentTokens}, MaxTokens = {MaxTokens}, RefillRate = {RefillRate}, IsRateLimited = {IsRateLimited} }}";
}
