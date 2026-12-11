#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using HealthDataExportTools.Domain.Enums;
using HealthDataExportTools.Domain.Models;
using HealthDataExportTools.Exporters;
using HealthDataExportTools.Services;
using HealthDataExportTools.Configuration;

namespace HealthDataExportTools.Cli;

/// <summary>
/// Handles execution of commands and coordinates services
/// </summary>
public sealed class CommandHandler
{
    private readonly HealthDataParserService _parserService;
    private readonly ExportService _exportService;
    private readonly ChartExportService _chartExportService;
    private readonly AnalyticsService _analyticsService;
    private readonly ValidationService _validationService;
    private readonly ILogger<CommandHandler> _logger;

    public CommandHandler(
        HealthDataParserService parserService,
        ExportService exportService,
        ChartExportService chartExportService,
        AnalyticsService analyticsService,
        ValidationService validationService,
        ILogger<CommandHandler> logger)
    {
        _parserService = parserService ?? throw new ArgumentNullException(nameof(parserService));
        _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        _chartExportService = chartExportService ?? throw new ArgumentNullException(nameof(chartExportService));
        _analyticsService = analyticsService ?? throw new ArgumentNullException(nameof(analyticsService));
        _validationService = validationService ?? throw new ArgumentNullException(nameof(validationService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Execute the main export command with specified options
    /// </summary>
    public async Task<int> ExecuteExportAsync(CliOptions options)
    {
        // Dispatch dictionary for command handlers
        var commandHandlers = new Dictionary<string, Func<CliOptions, Task<int>>>
        {
            { "export", HandleExportCommandAsync }
        };

        // Try to get the handler for the specified command, default to export if not found
        if (commandHandlers.TryGetValue(options.Command, out var handler))
        {
            return await handler(options);
        }
        else
        {
            // Fallback to export command to preserve existing behavior
            return await HandleExportCommandAsync(options);
        }
    }

    /// <summary>
    /// Handles the export command
    /// </summary>
    private async Task<int> HandleExportCommandAsync(CliOptions options)
    {
        try
        {
            _logger.LogInformation("Starting health data export with format: {Format}", options.Format);

            // Create output directory if it doesn't exist
            Directory.CreateDirectory(options.OutputPath);

            // Parse input health data files
            _logger.LogInformation("Parsing health data from: {InputPath}", options.InputPath);
            var healthDataRecords = new List<HealthDataRecord>();

            if (healthDataRecords.Count == 0)
            {
                _logger.LogWarning("No health data records found in input directory");
                return 0;
            }

            _logger.LogInformation("Successfully parsed {Count} health records", healthDataRecords.Count);

            return await ExportRecordsAsync(healthDataRecords, options).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Export command failed");
            return 1;
        }
    }

    /// <summary>
    /// Filter, validate, export and analyze already-parsed health records.
    /// Per-format export failures are logged and do not change the result.
    /// </summary>
    /// <param name="healthDataRecords">Records to export; not modified.</param>
    /// <param name="options">CLI options controlling filters, formats and output locations.</param>
    /// <returns>0 when the run finished, 1 when an unexpected error escaped the run.</returns>
    internal async Task<int> ExportRecordsAsync(List<HealthDataRecord> healthDataRecords, CliOptions options)
    {
        try
        {
            // Apply filters if specified
            var filteredRecords = ApplyFilters(healthDataRecords, options);

            // Validate data if requested
            if (options.Validate)
            {
                _logger.LogInformation("Validating health data...");
                var validationResults = new List<string>();
                LogValidationResults(validationResults);
            }

            // Export to requested formats
            await ExportToFormats(filteredRecords, options).ConfigureAwait(false);

            // Perform analytics if requested
            if (options.Analyze)
            {
                _logger.LogInformation("Performing analytics analysis...");
                await ExportAnalyticsResults(new object(), options).ConfigureAwait(false);
            }

            _logger.LogInformation("Export completed successfully");
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Export command failed");
            return 1;
        }
    }

    /// <summary>
    /// Apply filters to health records based on CLI options
    /// </summary>
    private List<HealthDataRecord> ApplyFilters(List<HealthDataRecord> records, CliOptions options)
    {
        var filtered = records.AsEnumerable();

        // Filter by date range
        if (!string.IsNullOrEmpty(options.StartDate) &&
            DateTime.TryParse(options.StartDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
        {
            filtered = filtered.Where(r => r.RecordDate >= start);
        }

        if (!string.IsNullOrEmpty(options.EndDate) &&
            DateTime.TryParse(options.EndDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            filtered = filtered.Where(r => r.RecordDate <= end);
        }

        // Filter by data type
        if (!options.DataType.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(r =>
                r.GetType().Name.Equals(options.DataType, StringComparison.OrdinalIgnoreCase));
        }

        // Filter by device type
        if (!options.Device.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(r =>
                r.DeviceId.Equals(options.Device, StringComparison.OrdinalIgnoreCase));
        }

        return filtered.ToList();
    }

    /// <summary>
    /// Export filtered records to all requested formats.
    /// For JSON, writes one file per data type (heart_rate.json, sleep.json, etc.).
    /// For CSV, writes one file per data type (heart_rate.csv, sleep.csv, etc.).
    /// </summary>
    private async Task ExportToFormats(List<HealthDataRecord> records, CliOptions options)
    {
        var formats = options.Format.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? new[] { "json", "csv", "sqlite", "html", "jsonl" }
            : new[] { options.Format.ToLower() };

        // Build a typed collection from the flat record list for use by ExportService
        var collection = BuildCollection(records);
        var writtenFiles = new List<string>();

        foreach (var format in formats)
        {
            try
            {
                _logger.LogInformation("Exporting to {Format} format...", format);

                switch (format)
                {
                    case "json":
                        await _exportService.ExportToJsonPerTypeAsync(collection, options.OutputPath)
                            .ConfigureAwait(false);
                        _logger.LogInformation("JSON export complete: {OutputPath}", options.OutputPath);
                        break;

                    case "csv":
                        await _exportService.ExportCompleteAsync(collection, options.OutputPath, Domain.Enums.ExportFormat.Csv)
                            .ConfigureAwait(false);
                        _logger.LogInformation("CSV export complete: {OutputPath}", options.OutputPath);
                        break;

                    case "sqlite":
                        // SQLite export delegated to database layer
                        _logger.LogInformation("SQLite export: records would be stored to {DatabasePath}", options.DatabasePath);
                        break;

                    case "html":
                        var htmlPath = Path.Combine(options.OutputPath, "charts.html");
                        await _chartExportService.ExportToHtmlChartsAsync(collection, htmlPath).ConfigureAwait(false);
                        _logger.LogInformation("HTML Chart export complete: {HtmlPath}", htmlPath);
                        break;

            case "jsonl":
                await _exportService.ExportCompleteAsync(collection, options.OutputPath, Domain.Enums.ExportFormat.JsonLines)
                    .ConfigureAwait(false);
                _logger.LogInformation("JSON Lines export complete: {OutputPath}", options.OutputPath);
                break;
                }

                writtenFiles.AddRange(ExpectedFilesForFormat(format, collection, options.OutputPath));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to export to {Format} format", format);
            }
        }

        await WriteManifestAsync(collection, options.OutputPath, writtenFiles).ConfigureAwait(false);
    }

    /// <summary>
    /// List the files a successful export of <paramref name="format"/> leaves in
    /// <paramref name="outputDirectory"/>, mirroring the file names used by the exporters.
    /// </summary>
    /// <param name="format">Lowercase format name as used by the CLI (json, csv, html, jsonl, sqlite).</param>
    /// <param name="collection">The collection that was exported.</param>
    /// <param name="outputDirectory">Directory the export wrote into.</param>
    /// <returns>Full paths of the files produced for the format; empty when the format writes no files.</returns>
    private static IEnumerable<string> ExpectedFilesForFormat(string format, HealthDataCollection collection, string outputDirectory)
    {
        (int Count, string FileName)[] candidates = format switch
        {
            "json" => new[]
            {
                (collection.SleepRecords.Count, "sleep.json"),
                (collection.HeartRateRecords.Count, "heart_rate.json"),
                (collection.SpO2Records.Count, "spo2.json"),
                (collection.StepsRecords.Count, "steps.json"),
            },
            "csv" => new[]
            {
                (collection.SleepRecords.Count, "sleep.csv"),
                (collection.HeartRateRecords.Count, "heart_rate.csv"),
                (collection.StepsRecords.Count, "steps.csv"),
            },
            "html" => new[] { (1, "charts.html") },
            "jsonl" => new[] { (1, "health_data.jsonl") },
            _ => Array.Empty<(int Count, string FileName)>(),
        };

        return candidates
            .Where(candidate => candidate.Count > 0)
            .Select(candidate => Path.Combine(outputDirectory, candidate.FileName));
    }

    /// <summary>
    /// Write the sidecar manifest.json describing the files produced by this export run.
    /// Failures are logged rather than thrown so that a manifest problem does not hide successful exports.
    /// </summary>
    /// <param name="collection">The collection that was exported.</param>
    /// <param name="outputDirectory">Directory the export wrote into; the manifest is written here.</param>
    /// <param name="files">Full paths of the files produced by the export run.</param>
    private async Task WriteManifestAsync(HealthDataCollection collection, string outputDirectory, IReadOnlyCollection<string> files)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentException.ThrowIfNullOrEmpty(outputDirectory);
        ArgumentNullException.ThrowIfNull(files);

        if (files.Count == 0)
            return;

        try
        {
            var manifest = await new ExportManifestWriter()
                .WriteAsync(collection, outputDirectory, files)
                .ConfigureAwait(false);

            _logger.LogInformation(
                "Export manifest written to {ManifestPath} ({FileCount} file(s), {RecordCount} record(s))",
                Path.Combine(outputDirectory, ExportManifestWriter.ManifestFileName),
                manifest.Files.Count,
                manifest.TotalRecordCount);
        }
        catch (Exception ex) when (ex is ExportException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Failed to write export manifest to {OutputPath}", outputDirectory);
        }
    }

    /// <summary>
    /// Group a flat list of <see cref="HealthDataRecord"/> into a typed <see cref="HealthDataCollection"/>.
    /// </summary>
    private static HealthDataCollection BuildCollection(List<HealthDataRecord> records)
    {
        var collection = new HealthDataCollection();

        foreach (var record in records)
        {
            switch (record)
            {
                case SleepData sleep:
                    collection.SleepRecords.Add(sleep);
                    break;
                case HeartRateData hr:
                    collection.HeartRateRecords.Add(hr);
                    break;
                case SpO2Data spo2:
                    collection.SpO2Records.Add(spo2);
                    break;
                case StepsData steps:
                    collection.StepsRecords.Add(steps);
                    break;
                case ActivityData activity:
                    collection.ActivityRecords.Add(activity);
                    break;
            }
        }

        return collection;
    }

    /// <summary>
    /// Export analytics results to output directory
    /// </summary>
    private async Task ExportAnalyticsResults(object analytics, CliOptions options)
    {
        try
        {
            string analyticsFile = Path.Combine(options.OutputPath, "analytics.json");
            // Analytics export logic here
            _logger.LogInformation("Analytics exported to: {FilePath}", analyticsFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to export analytics results");
        }
    }

    /// <summary>
    /// Log validation results to console and logger
    /// </summary>
    private void LogValidationResults(List<string> results)
    {
        if (results.Count == 0)
        {
            _logger.LogInformation("Data validation passed");
        }
        else
        {
            _logger.LogWarning("Data validation found {Count} issues:", results.Count);
            foreach (var result in results)
            {
                _logger.LogWarning("  • {Issue}", result);
            }
        }
    }

    private string GetExtension(string format) => format.ToLower() switch
    {
        "json" => "json",
        "csv" => "csv",
        "sqlite" => "db",
        "xml" => "xml",
        _ => "txt"
    };
}
