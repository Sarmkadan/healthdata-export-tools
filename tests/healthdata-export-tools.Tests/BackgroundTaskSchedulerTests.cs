#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using HealthDataExportTools.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace HealthDataExportTools.Tests
{
    public class BackgroundTaskSchedulerTests
    {
        [Fact]
        public async Task ScheduleOnce_LocalKindExecuteAt_FiresAtLocalInstant()
        {
            using var scheduler = CreateScheduler();
            var executeAtLocal = DateTime.Now.AddMilliseconds(300);
            var executedAt = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);

            scheduler.ScheduleOnce("local", () =>
            {
                executedAt.TrySetResult(DateTime.UtcNow);
                return Task.CompletedTask;
            }, executeAtLocal);

            // A wrong offset would delay by hours (or fire immediately), so the timeout and bound catch it.
            var fired = await executedAt.Task.WaitAsync(TimeSpan.FromSeconds(5));

            fired.Should().BeOnOrAfter(executeAtLocal.ToUniversalTime().AddMilliseconds(-20));
        }

        [Fact]
        public async Task ScheduleOnce_PastExecuteAt_RunsImmediately()
        {
            using var scheduler = CreateScheduler();
            var executed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            scheduler.ScheduleOnce("past", () =>
            {
                executed.TrySetResult();
                return Task.CompletedTask;
            }, DateTime.UtcNow.AddSeconds(-1));

            await executed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        [Fact]
        public void ScheduleOnce_DelayBeyondTaskDelayLimit_IsAcceptedAndCancellable()
        {
            using var scheduler = CreateScheduler();

            var id = scheduler.ScheduleOnce("far", () => Task.CompletedTask, DateTime.UtcNow.AddDays(30));

            scheduler.CancelTask(id).Should().BeTrue();
        }

        [Fact]
        public void ScheduleRecurring_IntervalBeyondTaskDelayLimit_IsAcceptedAndCancellable()
        {
            using var scheduler = CreateScheduler();

            var id = scheduler.ScheduleRecurring("far", () => Task.CompletedTask, TimeSpan.FromDays(30));

            scheduler.CancelTask(id).Should().BeTrue();
        }

        [Fact]
        public async Task CancelTask_RecurringTask_StopsBeforeNextExecution()
        {
            using var scheduler = CreateScheduler();
            var count = 0;

            var id = scheduler.ScheduleRecurring("recurring", () =>
            {
                Interlocked.Increment(ref count);
                return Task.CompletedTask;
            }, TimeSpan.FromMilliseconds(50));

            await WaitUntilAsync(() => Volatile.Read(ref count) >= 2);

            scheduler.CancelTask(id).Should().BeTrue();
            await Task.Delay(100); // allow an in-flight execution to finish
            var countAfterCancel = Volatile.Read(ref count);

            await Task.Delay(300); // several intervals

            Volatile.Read(ref count).Should().Be(countAfterCancel);
        }

        [Fact]
        public async Task Dispose_RecurringTasks_StopsAllLoops()
        {
            var scheduler = CreateScheduler();
            var first = 0;
            var second = 0;

            scheduler.ScheduleRecurring("first", () =>
            {
                Interlocked.Increment(ref first);
                return Task.CompletedTask;
            }, TimeSpan.FromMilliseconds(50));

            scheduler.ScheduleRecurring("second", () =>
            {
                Interlocked.Increment(ref second);
                return Task.CompletedTask;
            }, TimeSpan.FromMilliseconds(50));

            await WaitUntilAsync(() => Volatile.Read(ref first) >= 1 && Volatile.Read(ref second) >= 1);

            scheduler.Dispose();
            await Task.Delay(100); // allow in-flight executions to finish
            var firstAfterDispose = Volatile.Read(ref first);
            var secondAfterDispose = Volatile.Read(ref second);

            await Task.Delay(300);

            Volatile.Read(ref first).Should().Be(firstAfterDispose);
            Volatile.Read(ref second).Should().Be(secondAfterDispose);
        }

        [Fact]
        public void Dispose_CalledTwice_DoesNotThrow()
        {
            var scheduler = CreateScheduler();

            scheduler.Dispose();
            var act = () => scheduler.Dispose();

            act.Should().NotThrow();
        }

        [Fact]
        public void ScheduleOnce_AfterDispose_ThrowsObjectDisposedException()
        {
            var scheduler = CreateScheduler();
            scheduler.Dispose();

            var act = () => scheduler.ScheduleOnce("late", () => Task.CompletedTask, DateTime.UtcNow.AddMinutes(1));

            act.Should().Throw<ObjectDisposedException>();
        }

        private static BackgroundTaskScheduler CreateScheduler()
        {
            return new BackgroundTaskScheduler(Substitute.For<ILogger<BackgroundTaskScheduler>>());
        }

        private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException("Condition was not met within the timeout.");

                await Task.Delay(10);
            }
        }
    }
}
