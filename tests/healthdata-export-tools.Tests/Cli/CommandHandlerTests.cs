#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using HealthDataExportTools.Cli;
using HealthDataExportTools.Domain.Models;
using HealthDataExportTools.Services;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HealthDataExportTools.Tests.Cli
{
    /// <summary>
    /// Tests for <see cref="CommandHandler"/> dispatch, format expansion and failure isolation.
    /// Records are fed through <see cref="CommandHandler.ExportRecordsAsync"/>, so these tests do not
    /// depend on input parsing. Each test writes to its own temporary output directory.
    /// </summary>
    public class CommandHandlerTests : IDisposable
    {
        private readonly string _root;
        private readonly string _outputPath;
        private readonly CapturingLogger<CommandHandler> _logger = new();

        /// <summary>
        /// Creates an isolated temporary root for each test.
        /// </summary>
        public CommandHandlerTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "cmdhandler-tests-" + Guid.NewGuid().ToString("N"));
            _outputPath = Path.Combine(_root, "out");
        }

        /// <summary>
        /// Removes the temporary directory created for the test.
        /// </summary>
        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Theory]
        [InlineData("export")]
        [InlineData("unknown")]
        public async Task ExecuteExportAsync_UnknownCommand_FallsBackToExport(string command)
        {
            // Input path does not exist, so the export path returns 0 after creating the output directory.
            var sut = CreateSut();
            var options = CreateOptions(format: "all");
            options.Command = command;

            var exitCode = await sut.ExecuteExportAsync(options);

            exitCode.Should().Be(0);
            Directory.Exists(_outputPath).Should().BeTrue("the export handler creates the output directory before parsing");
            _logger.Messages.Should().Contain(m => m.StartsWith("Starting health data export with format:", StringComparison.Ordinal));
        }

        [Fact]
        public async Task ExportRecordsAsync_OneFormatThrows_OtherFormatsStillExportAndReturnsZero()
        {
            // A directory named charts.html makes the HTML exporter fail when it opens its file.
            Directory.CreateDirectory(Path.Combine(_outputPath, "charts.html"));
            var sut = CreateSut();

            var exitCode = await sut.ExportRecordsAsync(CreateRecords(), CreateOptions(format: "all"));

            exitCode.Should().Be(0, "per-format failures are caught in ExportToFormats and do not change the exit code");

            // Formats processed after the failing one (jsonl) and before it (json, csv) still produce files.
            File.Exists(Path.Combine(_outputPath, "sleep.json")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "heart_rate.json")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "sleep.csv")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "heart_rate.csv")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "health_data.jsonl")).Should().BeTrue();

            _logger.Entries.Should().Contain(e =>
                e.Level == LogLevel.Error &&
                e.Message == "Failed to export to html format" &&
                e.Exception != null);
            _logger.Messages.Should().Contain("Export completed successfully");
        }

        [Fact]
        public async Task ExportRecordsAsync_AllFormat_ExpandsToJsonCsvSqliteHtmlJsonl()
        {
            var sut = CreateSut();

            var exitCode = await sut.ExportRecordsAsync(CreateRecords(), CreateOptions(format: "all"));

            exitCode.Should().Be(0);

            // The "all" expansion dispatches each format once, in this order.
            _logger.Messages
                .Where(m => m.StartsWith("Exporting to ", StringComparison.Ordinal))
                .Should().Equal(
                    "Exporting to json format...",
                    "Exporting to csv format...",
                    "Exporting to sqlite format...",
                    "Exporting to html format...",
                    "Exporting to jsonl format...");

            // Files produced by the file-based formats.
            File.Exists(Path.Combine(_outputPath, "sleep.json")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "heart_rate.json")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "steps.json")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "sleep.csv")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "heart_rate.csv")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "steps.csv")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "charts.html")).Should().BeTrue();
            File.Exists(Path.Combine(_outputPath, "health_data.jsonl")).Should().BeTrue();

            // The sqlite format is a logged placeholder and writes no file.
            Directory.GetFiles(_outputPath, "*.db").Should().BeEmpty();
        }

        private CommandHandler CreateSut()
        {
            return new CommandHandler(
                new HealthDataParserService(new ValidationService()),
                new ExportService(),
                new ChartExportService(),
                new AnalyticsService(),
                new ValidationService(),
                _logger);
        }

        private CliOptions CreateOptions(string format)
        {
            return new CliOptions
            {
                OutputPath = _outputPath,
                DatabasePath = Path.Combine(_root, "healthdata.db"),
                Format = format,
                Validate = false,
            };
        }

        private static List<HealthDataRecord> CreateRecords()
        {
            var day = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);

            return new List<HealthDataRecord>
            {
                new SleepData
                {
                    RecordDate = day,
                    DeviceId = "zepp",
                    SleepStart = day.AddHours(-7),
                    SleepEnd = day,
                    DurationMinutes = 420,
                    DeepSleepMinutes = 90,
                    LightSleepMinutes = 200,
                    RemSleepMinutes = 90,
                    AwakeMinutes = 40,
                    Score = 80,
                },
                new HeartRateData
                {
                    RecordDate = day,
                    DeviceId = "zepp",
                    MinimumBpm = 50,
                    MaximumBpm = 120,
                    AverageBpm = 65,
                    MeasurementCount = 1,
                },
                new StepsData
                {
                    RecordDate = day,
                    DeviceId = "zepp",
                    TotalSteps = 8000,
                },
            };
        }

        /// <summary>
        /// Minimal <see cref="ILogger{T}"/> that keeps formatted messages so tests can assert on them.
        /// </summary>
        private sealed class CapturingLogger<T> : ILogger<T>
        {
            /// <summary>
            /// Every entry logged, in order, with its level and exception.
            /// </summary>
            public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

            /// <summary>
            /// Formatted message text of every entry, in order.
            /// </summary>
            public IEnumerable<string> Messages => Entries.Select(e => e.Message);

            /// <inheritdoc />
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            /// <inheritdoc />
            public bool IsEnabled(LogLevel logLevel) => true;

            /// <inheritdoc />
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                Entries.Add((logLevel, formatter(state, exception), exception));
            }
        }
    }
}
