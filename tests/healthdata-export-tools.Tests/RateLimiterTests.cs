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

    [Fact]
    public void TryAcquire_ConcurrentCallers_GrantsExactlyCapacity()
    {
        var logger = Substitute.For<ILogger<RateLimiter>>();
        // Refill rate 0: only the initial capacity can ever be granted
        var rateLimiter = new RateLimiter(logger, defaultCapacity: 25, refillRate: 0);
        var granted = 0;

        Parallel.For(0, 1000, _ =>
        {
            if (rateLimiter.TryAcquire("shared", 1))
                Interlocked.Increment(ref granted);
        });

        granted.Should().Be(25);
        rateLimiter.GetStatus("shared").CurrentTokens.Should().BeGreaterThanOrEqualTo(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void TryAcquire_NonPositiveTokens_ThrowsArgumentOutOfRange(int tokensRequired)
    {
        var logger = Substitute.For<ILogger<RateLimiter>>();
        var rateLimiter = new RateLimiter(logger, defaultCapacity: 10, refillRate: 10);

        var act = () => rateLimiter.TryAcquire("test", tokensRequired);

        act.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("tokensRequired");
    }

    [Fact]
    public async Task AcquireAsync_CancelledWhileWaiting_ThrowsOperationCanceledException()
    {
        var logger = Substitute.For<ILogger<RateLimiter>>();
        // Capacity 1 with no refill: the second acquire can only succeed after the wait is cancelled
        var rateLimiter = new RateLimiter(logger, defaultCapacity: 1, refillRate: 0);
        rateLimiter.TryAcquire("test", 1).Should().BeTrue();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var act = () => rateLimiter.AcquireAsync("test", 1, TimeSpan.FromSeconds(30), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task AcquireAsync_TokensRequiredAboveCapacity_ThrowsArgumentOutOfRangeImmediately()
    {
        var logger = Substitute.For<ILogger<RateLimiter>>();
        var rateLimiter = new RateLimiter(logger, defaultCapacity: 10, refillRate: 10);

        // Default maxWait is 30 s; the call must fail fast rather than wait for that timeout
        var act = () => rateLimiter.AcquireAsync("test", 11);

        var exception = await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exception.Which.ParamName.Should().Be("tokensRequired");
    }
}
