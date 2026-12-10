#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Net;
using FluentAssertions;
using HealthDataExportTools.Integration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace HealthDataExportTools.Tests
{
    public class RetryHandlerTests
    {
        [Fact]
        public async Task ExecuteAsync_ThresholdFailures_OpensCircuitAndRejectsNextCallWithoutInvokingOperation()
        {
            var handler = CreateHandler(new RetryHandlerOptions
            {
                MaxRetries = 0,
                InitialDelayMs = 1,
                MaxDelayMs = 1,
                CircuitBreakerFailureThreshold = 3,
                CircuitBreakerMaxBackoffMs = 60_000
            });
            int invocations = 0;
            Func<Task<int>> failing = () =>
            {
                invocations++;
                return Task.FromException<int>(TransientException());
            };

            for (int i = 0; i < 3; i++)
            {
                await FluentActions.Awaiting(() => handler.ExecuteAsync("op", failing))
                    .Should().ThrowAsync<HttpRequestException>();
            }

            handler.CircuitBreakerState.Should().Be(CircuitBreakerState.Open);
            handler.ConsecutiveFailures.Should().Be(3);

            invocations = 0;
            await FluentActions.Awaiting(() => handler.ExecuteAsync("op", failing))
                .Should().ThrowAsync<InvalidOperationException>();
            invocations.Should().Be(0);
        }

        [Fact]
        public void Execute_ThresholdFailures_OpensCircuitAndRejectsNextCallWithoutInvokingOperation()
        {
            var handler = CreateHandler(new RetryHandlerOptions
            {
                MaxRetries = 0,
                InitialDelayMs = 1,
                MaxDelayMs = 1,
                CircuitBreakerFailureThreshold = 2,
                CircuitBreakerMaxBackoffMs = 60_000
            });
            int invocations = 0;
            Func<int> failing = () =>
            {
                invocations++;
                throw TransientException();
            };

            for (int i = 0; i < 2; i++)
            {
                FluentActions.Invoking(() => handler.Execute("op", failing))
                    .Should().Throw<HttpRequestException>();
            }

            handler.CircuitBreakerState.Should().Be(CircuitBreakerState.Open);

            invocations = 0;
            FluentActions.Invoking(() => handler.Execute("op", failing))
                .Should().Throw<InvalidOperationException>();
            invocations.Should().Be(0);
        }

        [Fact]
        public async Task ExecuteAsync_SuccessesAfterBackoff_ClosesHalfOpenCircuitAtSuccessThreshold()
        {
            var handler = CreateHandler(new RetryHandlerOptions
            {
                MaxRetries = 0,
                InitialDelayMs = 1,
                MaxDelayMs = 1,
                CircuitBreakerFailureThreshold = 1,
                CircuitBreakerSuccessThreshold = 2,
                CircuitBreakerMaxBackoffMs = 50,
                CircuitBreakerHalfOpenMinDelayMs = 1
            });

            await FluentActions.Awaiting(() => handler.ExecuteAsync<int>("op", () => Task.FromException<int>(TransientException())))
                .Should().ThrowAsync<HttpRequestException>();
            handler.CircuitBreakerState.Should().Be(CircuitBreakerState.Open);

            await Task.Delay(100);

            (await handler.ExecuteAsync("op", () => Task.FromResult(1))).Should().Be(1);
            handler.CircuitBreakerState.Should().Be(CircuitBreakerState.HalfOpen);

            (await handler.ExecuteAsync("op", () => Task.FromResult(2))).Should().Be(2);
            handler.CircuitBreakerState.Should().Be(CircuitBreakerState.Closed);
        }

        [Fact]
        public async Task ExecuteAsync_Success_ResetsConsecutiveFailures()
        {
            var handler = CreateHandler(new RetryHandlerOptions
            {
                MaxRetries = 0,
                InitialDelayMs = 1,
                MaxDelayMs = 1,
                CircuitBreakerFailureThreshold = 5
            });

            for (int i = 0; i < 2; i++)
            {
                await FluentActions.Awaiting(() => handler.ExecuteAsync<int>("op", () => Task.FromException<int>(TransientException())))
                    .Should().ThrowAsync<HttpRequestException>();
            }
            handler.ConsecutiveFailures.Should().Be(2);

            (await handler.ExecuteAsync("op", () => Task.FromResult(42))).Should().Be(42);

            handler.ConsecutiveFailures.Should().Be(0);
            handler.CircuitBreakerState.Should().Be(CircuitBreakerState.Closed);
        }

        [Fact]
        public async Task ExecuteAsync_NonRetryableException_DoesNotCountTowardCircuitBreaker()
        {
            var handler = CreateHandler(new RetryHandlerOptions
            {
                MaxRetries = 0,
                InitialDelayMs = 1,
                MaxDelayMs = 1,
                CircuitBreakerFailureThreshold = 1
            });

            await FluentActions.Awaiting(() => handler.ExecuteAsync<int>("op", () => Task.FromException<int>(new ArgumentException("bad input"))))
                .Should().ThrowAsync<ArgumentException>();

            handler.ConsecutiveFailures.Should().Be(0);
            handler.CircuitBreakerState.Should().Be(CircuitBreakerState.Closed);
        }

        private static RetryHandler CreateHandler(RetryHandlerOptions options)
        {
            return new RetryHandler(Substitute.For<ILogger<RetryHandler>>(), options);
        }

        private static HttpRequestException TransientException()
        {
            return new HttpRequestException("transient failure", null, HttpStatusCode.ServiceUnavailable);
        }
    }
}
