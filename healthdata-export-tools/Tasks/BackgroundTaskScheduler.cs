#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace HealthDataExportTools.Tasks;

/// <summary>
/// Background task scheduler for deferred and recurring operations
/// </summary>
public sealed class BackgroundTaskScheduler : IDisposable
{
    // Task.Delay rejects delays above Int32.MaxValue milliseconds (~24.8 days).
    private static readonly TimeSpan MaxSingleDelay = TimeSpan.FromMilliseconds(int.MaxValue);

    private readonly Dictionary<string, ScheduledTask> _scheduledTasks;
    private readonly ReaderWriterLockSlim _tasksLock;
    private readonly ILogger<BackgroundTaskScheduler> _logger;
    private readonly List<Task> _runningTasks;
    private bool _disposed;

    public BackgroundTaskScheduler(ILogger<BackgroundTaskScheduler> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _scheduledTasks = new Dictionary<string, ScheduledTask>();
        _runningTasks = new List<Task>();
        _tasksLock = new ReaderWriterLockSlim();
    }

    /// <summary>
    /// Schedule a task to run once at a specific time
    /// </summary>
    /// <remarks>
    /// A <paramref name="executeAt"/> with <see cref="DateTimeKind.Local"/> is converted to UTC using the
    /// machine time zone. <see cref="DateTimeKind.Utc"/> and <see cref="DateTimeKind.Unspecified"/> values are
    /// both interpreted as UTC. A time that is already in the past runs immediately.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The scheduler has been disposed.</exception>
    public string ScheduleOnce(string taskName, Func<Task> action, DateTime executeAt)
    {
        if (string.IsNullOrEmpty(taskName))
            throw new ArgumentException("Task name cannot be empty", nameof(taskName));

        var taskId = Guid.NewGuid().ToString();
        var executeAtUtc = executeAt.Kind == DateTimeKind.Local ? executeAt.ToUniversalTime() : executeAt;
        var cancellation = new CancellationTokenSource();
        TimeSpan delay;

        _tasksLock.EnterWriteLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var scheduledTask = new ScheduledTask
            {
                Id = taskId,
                Name = taskName,
                ExecuteAt = executeAt,
                IsRecurring = false,
                CreatedAt = DateTime.UtcNow,
                Cancellation = cancellation
            };

            _scheduledTasks[taskId] = scheduledTask;

            // Calculate delay and schedule execution
            delay = executeAtUtc - DateTime.UtcNow;
            _logger.LogInformation("Task scheduled once: {TaskName} at {ExecuteAt}", taskName, executeAt);
        }
        finally
        {
            _tasksLock.ExitWriteLock();
        }

        // Start outside the write lock: ExecuteTaskAsync takes the lock itself.
        if (delay > TimeSpan.Zero)
            _ = RunOnceAfterDelayAsync();
        else
            _ = ExecuteTaskAsync(taskId, action);

        return taskId;

        async Task RunOnceAfterDelayAsync()
        {
            try
            {
                await DelayAsync(delay, cancellation.Token).ConfigureAwait(false);
                await ExecuteTaskAsync(taskId, action).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Cancelled before it was due; nothing to execute.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Scheduled task loop failed: {TaskId}", taskId);
            }
        }
    }

    /// <summary>
    /// Schedule a recurring task
    /// </summary>
    /// <exception cref="ObjectDisposedException">The scheduler has been disposed.</exception>
    public string ScheduleRecurring(
        string taskName,
        Func<Task> action,
        TimeSpan interval,
        TimeSpan? initialDelay = null)
    {
        if (string.IsNullOrEmpty(taskName))
            throw new ArgumentException("Task name cannot be empty", nameof(taskName));

        if (interval.TotalMilliseconds <= 0)
            throw new ArgumentException("Interval must be positive", nameof(interval));

        var taskId = Guid.NewGuid().ToString();
        var firstDelay = initialDelay ?? interval;
        var cancellation = new CancellationTokenSource();

        _tasksLock.EnterWriteLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var scheduledTask = new ScheduledTask
            {
                Id = taskId,
                Name = taskName,
                Interval = interval,
                IsRecurring = true,
                CreatedAt = DateTime.UtcNow,
                Cancellation = cancellation
            };

            _scheduledTasks[taskId] = scheduledTask;

            _logger.LogInformation("Recurring task scheduled: {TaskName} every {Interval}",
                taskName, interval);
        }
        finally
        {
            _tasksLock.ExitWriteLock();
        }

        _ = RunRecurringAsync();
        return taskId;

        async Task RunRecurringAsync()
        {
            try
            {
                await DelayAsync(firstDelay, cancellation.Token).ConfigureAwait(false);

                while (!cancellation.IsCancellationRequested)
                {
                    await ExecuteTaskAsync(taskId, action).ConfigureAwait(false);
                    await DelayAsync(interval, cancellation.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // CancelTask or Dispose stopped the loop.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Recurring task loop failed: {TaskId}", taskId);
            }
        }
    }

    /// <summary>
    /// Cancel a scheduled task. A recurring task does not run again after this returns;
    /// an execution already in progress is allowed to finish.
    /// </summary>
    /// <returns><see langword="true"/> if the task was found and cancelled; otherwise <see langword="false"/>.</returns>
    public bool CancelTask(string taskId)
    {
        CancellationTokenSource cancellation;

        _tasksLock.EnterWriteLock();
        try
        {
            if (!_scheduledTasks.Remove(taskId, out var task))
                return false;

            cancellation = task.Cancellation;
            _logger.LogInformation("Task cancelled: {TaskId}", taskId);
        }
        finally
        {
            _tasksLock.ExitWriteLock();
        }

        // Cancel outside the lock: continuations of the cancelled delay may run synchronously.
        cancellation.Cancel();
        return true;
    }

    /// <summary>
    /// Cancels all scheduled tasks and stops their loops. Tasks already executing are not interrupted.
    /// Scheduling after disposal throws <see cref="ObjectDisposedException"/>. Calling this more than once has no effect.
    /// </summary>
    public void Dispose()
    {
        List<CancellationTokenSource> cancellations;

        _tasksLock.EnterWriteLock();
        try
        {
            if (_disposed)
                return;

            _disposed = true;
            cancellations = _scheduledTasks.Values.Select(t => t.Cancellation).ToList();
            _scheduledTasks.Clear();
        }
        finally
        {
            _tasksLock.ExitWriteLock();
        }

        foreach (var cancellation in cancellations)
            cancellation.Cancel();
    }

    /// <summary>
    /// Get all scheduled tasks
    /// </summary>
    public List<ScheduledTask> GetScheduledTasks()
    {
        _tasksLock.EnterReadLock();
        try
        {
            return _scheduledTasks.Values.ToList();
        }
        finally
        {
            _tasksLock.ExitReadLock();
        }
    }

    /// <summary>
    /// Get a specific scheduled task
    /// </summary>
    public ScheduledTask? GetTask(string taskId)
    {
        _tasksLock.EnterReadLock();
        try
        {
            return _scheduledTasks.TryGetValue(taskId, out var task) ? task : null;
        }
        finally
        {
            _tasksLock.ExitReadLock();
        }
    }

    /// <summary>
    /// Execute a task
    /// </summary>
    private async Task ExecuteTaskAsync(string taskId, Func<Task> action)
    {
        try
        {
            _tasksLock.EnterUpgradeableReadLock();
            try
            {
                if (!_scheduledTasks.TryGetValue(taskId, out var task))
                    return;

                task.LastExecutedAt = DateTime.UtcNow;
                task.ExecutionCount++;
            }
            finally
            {
                _tasksLock.ExitUpgradeableReadLock();
            }

            _logger.LogDebug("Executing task: {TaskId}", taskId);
            await action().ConfigureAwait(false);

            _tasksLock.EnterUpgradeableReadLock();
            try
            {
                if (_scheduledTasks.TryGetValue(taskId, out var task))
                {
                    task.LastCompletedAt = DateTime.UtcNow;
                }
            }
            finally
            {
                _tasksLock.ExitUpgradeableReadLock();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing task: {TaskId}", taskId);
        }
    }

    /// <summary>
    /// Waits for <paramref name="delay"/>, splitting it into chunks that Task.Delay accepts.
    /// </summary>
    private static async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var remaining = delay;
        while (remaining > MaxSingleDelay)
        {
            await Task.Delay(MaxSingleDelay, cancellationToken).ConfigureAwait(false);
            remaining -= MaxSingleDelay;
        }

        await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Information about a scheduled task
/// </summary>
public sealed class ScheduledTask
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime? ExecuteAt { get; set; }
    public TimeSpan? Interval { get; set; }
    public bool IsRecurring { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastExecutedAt { get; set; }
    public DateTime? LastCompletedAt { get; set; }
    public int ExecutionCount { get; set; }

    /// <summary>
    /// Cancels the delay and loop of this task; owned by <see cref="BackgroundTaskScheduler"/>.
    /// </summary>
    internal CancellationTokenSource Cancellation { get; init; } = new();

    public bool IsPending => !LastExecutedAt.HasValue;
    public bool IsRunning => LastExecutedAt.HasValue && !LastCompletedAt.HasValue;
    public bool IsCompleted => LastCompletedAt.HasValue;
}
