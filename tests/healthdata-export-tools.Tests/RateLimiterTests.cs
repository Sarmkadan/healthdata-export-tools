using FluentAssertions;
using HealthDataExportTools.Interceptors;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace HealthDataExportTools.Tests;

public class RateLimiterTests
{
    [Fact]
    public async Task TryAcquire_RefillsTokensOverTime()
    {
        var logger = Substitute.For<ILogger<RateLimiter>>();
        // Capacity: 10, Refill rate: 10 tokens/sec
        var rateLimiter = new RateLimiter(logger, defaultCapacity: 10, refillRate: 10);

        // Consume all tokens
        rateLimiter.TryAcquire("test", 10).Should().BeTrue();
        rateLimiter.TryAcquire("test", 1).Should().BeFalse();

        // Wait long enough to refill to capacity: 10 tokens/sec * 1.2s = 12, capped at 10
        await Task.Delay(1200);

        // Refill is capped at capacity, so more than 10 tokens can never be granted
        rateLimiter.TryAcquire("test", 11).Should().BeFalse();
        rateLimiter.TryAcquire("test", 10).Should().BeTrue();
    }
}
