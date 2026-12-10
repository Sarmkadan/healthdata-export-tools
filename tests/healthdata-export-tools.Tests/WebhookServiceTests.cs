#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HealthDataExportTools.Configuration;
using HealthDataExportTools.Integration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace HealthDataExportTools.Tests
{
    public class WebhookServiceTests
    {
        private const string SleepUrl = "https://hooks.example.test/sleep";
        private const string HeartRateUrl = "https://hooks.example.test/heart-rate";

        [Fact]
        public async Task TriggerWebhooksAsync_WhenFirstAttemptFailsAndRetryDelays_CompletesWithoutSynchronizationLockException()
        {
            var calls = 0;
            var handler = new FakeHttpMessageHandler(async (request, ct) =>
            {
                var call = Interlocked.Increment(ref calls);
                await Task.Delay(50, ct);
                return new HttpResponseMessage(call == 1 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK);
            });
            var service = CreateService(handler, maxRetryAttempts: 1);
            service.RegisterWebhook(SleepUrl, "sleep.synced");

            // The retry back-off (2s) resumes on a thread-pool thread; the old code released
            // the reader lock there and threw SynchronizationLockException.
            await service.TriggerWebhooksAsync("sleep.synced", new { ok = true });

            calls.Should().Be(2);
            var webhook = service.GetRegisteredWebhooks().Should().ContainSingle().Subject;
            webhook.SuccessCount.Should().Be(1);
            webhook.FailureCount.Should().Be(1);
        }

        [Fact]
        public async Task RegisterWebhook_WhileTriggerIsInFlight_CompletesWithoutBlocking()
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handler = new FakeHttpMessageHandler(async (request, ct) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var service = CreateService(handler, maxRetryAttempts: 0);
            service.RegisterWebhook(SleepUrl, "sleep.synced");

            var trigger = service.TriggerWebhooksAsync("sleep.synced", new { ok = true });
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Registration runs on another thread so a held lock shows up as a timeout instead of a hang.
            await Task.Run(() => service.RegisterWebhook(HeartRateUrl, "heart.rate")).WaitAsync(TimeSpan.FromSeconds(5));
            service.GetRegisteredWebhooks().Should().HaveCount(2);

            release.SetResult();
            await trigger.WaitAsync(TimeSpan.FromSeconds(5));
        }

        private static WebhookService CreateService(HttpMessageHandler handler, int maxRetryAttempts)
        {
            var options = Options.Create(new WebhookOptions { MaxRetryAttempts = maxRetryAttempts });
            var logger = Substitute.For<ILogger<WebhookService>>();
            return new WebhookService(new HttpClient(handler), logger, options);
        }

        private sealed class FakeHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

            public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
            {
                _respond = respond;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                _respond(request, cancellationToken);
        }
    }
}
