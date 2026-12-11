#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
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
        private const string UpperCaseSleepUrl = "https://hooks.example.test/sleep-upper";
        private const string InactiveSleepUrl = "https://hooks.example.test/sleep-inactive";

        [Fact]
        public async Task TriggerWebhooksAsync_WithEventTypeDifferingInCase_InvokesOnlyActiveMatchingWebhooks()
        {
            var handler = new FakeHttpMessageHandler((request, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            var service = CreateService(handler, maxRetryAttempts: 0);
            service.RegisterWebhook(SleepUrl, "sleep.synced");
            service.RegisterWebhook(UpperCaseSleepUrl, "SLEEP.SYNCED");
            service.RegisterWebhook(HeartRateUrl, "heart.rate");
            service.RegisterWebhook(InactiveSleepUrl, "sleep.synced", isActive: false);

            await service.TriggerWebhooksAsync("Sleep.Synced", new { ok = true });

            handler.Requests.Select(r => r.Url).Should().BeEquivalentTo(new[] { SleepUrl, UpperCaseSleepUrl });
        }

        [Fact]
        public async Task TriggerWebhooksAsync_AfterSetWebhookActiveFalse_DoesNotInvokeWebhook()
        {
            var handler = new FakeHttpMessageHandler((request, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            var service = CreateService(handler, maxRetryAttempts: 0);
            service.RegisterWebhook(SleepUrl, "sleep.synced");
            var id = service.GetRegisteredWebhooks().Should().ContainSingle().Subject.Id;

            service.SetWebhookActive(id, false).Should().BeTrue();
            await service.TriggerWebhooksAsync("sleep.synced", new { ok = true });

            handler.Requests.Should().BeEmpty();
        }

        [Fact]
        public void UnregisterWebhook_UnknownId_ReturnsFalseAndKeepsRegistrations()
        {
            var handler = new FakeHttpMessageHandler((request, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            var service = CreateService(handler, maxRetryAttempts: 0);
            service.RegisterWebhook(SleepUrl, "sleep.synced");

            service.UnregisterWebhook("does-not-exist").Should().BeFalse();
            service.GetRegisteredWebhooks().Should().ContainSingle();
        }

        [Fact]
        public async Task TriggerWebhooksAsync_WhenServerAlwaysFails_RetriesUpToMaxRetryAttempts()
        {
            var handler = new FakeHttpMessageHandler((request, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
            var service = CreateService(handler, maxRetryAttempts: 1);
            service.RegisterWebhook(SleepUrl, "sleep.synced");

            await service.TriggerWebhooksAsync("sleep.synced", new { ok = true });

            // One initial attempt plus MaxRetryAttempts retries.
            handler.Requests.Should().HaveCount(2);
            var webhook = service.GetRegisteredWebhooks().Should().ContainSingle().Subject;
            webhook.FailureCount.Should().Be(2);
            webhook.SuccessCount.Should().Be(0);
            webhook.LastInvokedAt.Should().BeNull();
        }

        [Fact]
        public async Task TriggerWebhooksAsync_WhenResponseSucceeds_RecordsSuccessAndLastInvokedAt()
        {
            var handler = new FakeHttpMessageHandler((request, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            var service = CreateService(handler, maxRetryAttempts: 0);
            service.RegisterWebhook(SleepUrl, "sleep.synced");
            var before = DateTime.UtcNow;

            await service.TriggerWebhooksAsync("sleep.synced", new { ok = true });

            var webhook = service.GetRegisteredWebhooks().Should().ContainSingle().Subject;
            webhook.SuccessCount.Should().Be(1);
            webhook.FailureCount.Should().Be(0);
            webhook.LastInvokedAt.Should().NotBeNull();
            webhook.LastInvokedAt!.Value.Should().BeOnOrAfter(before);
        }

        [Fact]
        public async Task TriggerWebhooksAsync_PostsJsonBodyWithEventTypePayloadAndIncrementingRetryCount()
        {
            var calls = 0;
            var handler = new FakeHttpMessageHandler((request, ct) =>
            {
                var call = Interlocked.Increment(ref calls);
                return Task.FromResult(new HttpResponseMessage(
                    call == 1 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK));
            });
            var service = CreateService(handler, maxRetryAttempts: 1);
            service.RegisterWebhook(SleepUrl, "sleep.synced");

            await service.TriggerWebhooksAsync("sleep.synced", new { score = 87 });

            var bodies = handler.Requests.Select(r => JsonNode.Parse(r.Body)!.AsObject()).ToList();
            bodies.Should().HaveCount(2);
            bodies.Select(b => b["eventType"]!.GetValue<string>()).Should().AllBeEquivalentTo("sleep.synced");
            bodies.Select(b => b["payload"]!["score"]!.GetValue<int>()).Should().AllBeEquivalentTo(87);
            bodies.Select(b => b["retryCount"]!.GetValue<int>()).Should().Equal(0, 1);
        }

        [Fact]
        public void RegisterWebhook_WithEmptyUrl_ThrowsArgumentException()
        {
            var handler = new FakeHttpMessageHandler((request, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            var service = CreateService(handler, maxRetryAttempts: 0);

            var act = () => service.RegisterWebhook(string.Empty, "sleep.synced");

            act.Should().Throw<ArgumentException>().WithParameterName("url");
            service.GetRegisteredWebhooks().Should().BeEmpty();
        }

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

        private sealed record RecordedRequest(string Url, string Body);

        private sealed class FakeHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

            public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
            {
                _respond = respond;
            }

            /// <summary>Every request received, in arrival order, with its body read as text.</summary>
            public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content is null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                Requests.Enqueue(new RecordedRequest(request.RequestUri!.ToString(), body));
                return await _respond(request, cancellationToken);
            }
        }
    }
}
