#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Text;

namespace HealthDataExportTools.Services;

/// <summary>
/// Configuration options for CSV export, including column selection, delimiter,
/// encoding, file naming and date formatting.
/// Call <see cref="Validate"/> (or use the validating constructor) to ensure all
/// settings are consistent before starting an export.
/// </summary>
public sealed class CsvExportOptions
{
    private static readonly HashSet<char> InvalidPathChars =
        new(Path.GetInvalidFileNameChars());

    // -- Known column names per data type (used for consistency checks) -------

    private static readonly HashSet<string> ValidSleepColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "Date", "Duration", "DeepSleep", "LightSleep", "REM", "Awake", "Quality", "Score", "AvgHeartRate"
    };

    private static readonly HashSet<string> ValidHeartRateColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "Date", "MinBpm", "MaxBpm", "AvgBpm", "RestingBpm", "Measurements", "StressLevel", "CardioZone",
        "Zone1Minutes", "Zone2Minutes", "Zone3Minutes", "Zone4Minutes", "Zone5Minutes"
    };

    private static readonly HashSet<string> ValidSpO2Columns = new(StringComparer.OrdinalIgnoreCase)
    {
        "Date", "MinPercentage", "MaxPercentage", "AvgPercentage", "Measurements"
    };

    private static readonly HashSet<string> ValidStepsColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "Date", "Steps", "DistanceKm", "Calories", "GoalAchievement", "ActiveMinutes", "Walking", "Running"
    };

    /// <summary>
    /// Creates a default (unvalidated) instance. Call <see cref="Validate"/> before use.
    /// </summary>
    public CsvExportOptions() { }

    /// <summary>
    /// Creates a validated instance. Throws immediately if any setting is invalid.
    /// </summary>
    /// <param name="delimiter">Field delimiter character.</param>
    /// <param name="encodingName">IANA encoding name (e.g. "utf-8").</param>
    /// <param name="fileNamePattern">Output file name pattern (must be non-empty, no invalid path chars).</param>
    /// <param name="includeHeader">Whether to write a header row.</param>
    public CsvExportOptions(
        char delimiter,
        string encodingName,
        string fileNamePattern,
        bool includeHeader = true)
    {
        Delimiter = delimiter;
        EncodingName = encodingName;
        FileNamePattern = fileNamePattern;
        IncludeHeader = includeHeader;
        Validate();
    }

    // -- Export scope flags ----------------------------------------------------

    /// <summary>
    /// Include sleep records in the export. Default: true.
    /// </summary>
    public bool IncludeSleep { get; set; } = true;

    /// <summary>
    /// Include heart rate records in the export. Default: true.
    /// </summary>
    public bool IncludeHeartRate { get; set; } = true;

    /// <summary>
    /// Include SpO2 records in the export. Default: true.
    /// </summary>
    public bool IncludeSpO2 { get; set; } = true;

    /// <summary>
    /// Include steps records in the export. Default: true.
    /// </summary>
    public bool IncludeSteps { get; set; } = true;

    /// <summary>
    /// Include activity records in the export. Default: true.
    /// </summary>
    public bool IncludeActivity { get; set; } = true;

    // -- Formatting -----------------------------------------------------------

    /// <summary>
    /// Date format string used for all date columns. Defaults to ISO 8601 ("yyyy-MM-dd").
    /// </summary>
    public string DateFormat { get; set; } = "yyyy-MM-dd";

    /// <summary>
    /// Field delimiter character. Must be a single non-whitespace character.
    /// Default: ',' (comma).
    /// </summary>
    public char Delimiter { get; set; } = ',';

    /// <summary>
    /// IANA encoding name used when writing CSV files (e.g. "utf-8", "iso-8859-1").
    /// Must be resolvable via <see cref="Encoding.GetEncoding(string)"/>.
    /// Default: "utf-8".
    /// </summary>
    public string EncodingName { get; set; } = "utf-8";

    /// <summary>
    /// Output file name pattern. Must be non-empty and must not contain
    /// characters that are invalid in file names on the current OS.
    /// Default: "{type}".
    /// </summary>
    public string FileNamePattern { get; set; } = "{type}";

    /// <summary>
    /// Whether to write a header row as the first line of each CSV file.
    /// When false, <see cref="SleepColumns"/>, <see cref="HeartRateColumns"/>,
    /// <see cref="SpO2Columns"/> and <see cref="StepsColumns"/> must be null or empty
    /// (column selection without a header is ambiguous).
    /// Default: true.
    /// </summary>
    public bool IncludeHeader { get; set; } = true;

    // -- Column selection -----------------------------------------------------

    /// <summary>
    /// Subset of sleep column names to include. When null or empty, all columns are exported.
    /// Recognised names: Date, Duration, DeepSleep, LightSleep, REM, Awake, Quality, Score, AvgHeartRate.
    /// </summary>
    public IReadOnlyList<string>? SleepColumns { get; set; }

    /// <summary>
    /// Subset of heart rate column names to include. When null or empty, all columns are exported.
    /// Recognised names: Date, MinBpm, MaxBpm, AvgBpm, RestingBpm, Measurements, StressLevel, CardioZone,
    /// Zone1Minutes, Zone2Minutes, Zone3Minutes, Zone4Minutes, Zone5Minutes.
    /// </summary>
    public IReadOnlyList<string>? HeartRateColumns { get; set; }

    /// <summary>
    /// Subset of SpO2 column names to include. When null or empty, all columns are exported.
    /// Recognised names: Date, MinPercentage, MaxPercentage, AvgPercentage, Measurements.
    /// </summary>
    public IReadOnlyList<string>? SpO2Columns { get; set; }

    /// <summary>
    /// Subset of steps column names to include. When null or empty, all columns are exported.
    /// Recognised names: Date, Steps, DistanceKm, Calories, GoalAchievement, ActiveMinutes, Walking, Running.
    /// </summary>
    public IReadOnlyList<string>? StepsColumns { get; set; }

    // -- Validation -----------------------------------------------------------

    /// <summary>
    /// Validates every configurable property and throws a descriptive
    /// <see cref="ArgumentException"/> on the first violation found.
    /// </summary>
    /// <exception cref="ArgumentException">One or more settings are invalid.</exception>
    public void Validate()
    {
        ValidateDelimiter();
        ValidateEncoding();
        ValidateFileNamePattern();
        ValidateHeaderColumnConsistency();
    }

    private void ValidateDelimiter()
    {
        if (char.IsWhiteSpace(Delimiter))
            throw new ArgumentException(
                $"Delimiter must be a single non-whitespace character, but got U+{(int)Delimiter:X4} ('{Delimiter}').",
                nameof(Delimiter));
    }

    private void ValidateEncoding()
    {
        if (string.IsNullOrWhiteSpace(EncodingName))
            throw new ArgumentException(
                "EncodingName must not be null or whitespace.",
                nameof(EncodingName));

        try
        {
            Encoding.GetEncoding(EncodingName);
        }
        catch (ArgumentException)
        {
            throw new ArgumentException(
                $"EncodingName '{EncodingName}' is not a recognised encoding. " +
                "Use an IANA name such as 'utf-8' or 'iso-8859-1'.",
                nameof(EncodingName));
        }
    }

    private void ValidateFileNamePattern()
    {
        if (string.IsNullOrEmpty(FileNamePattern))
            throw new ArgumentException(
                "FileNamePattern must not be null or empty.",
                nameof(FileNamePattern));

        foreach (char c in FileNamePattern)
        {
            if (InvalidPathChars.Contains(c))
                throw new ArgumentException(
                    $"FileNamePattern contains invalid path character U+{(int)c:X4} ('{c}').",
                    nameof(FileNamePattern));
        }
    }

    private void ValidateHeaderColumnConsistency()
    {
        if (!IncludeHeader)
        {
            bool hasColumnSelection =
                (SleepColumns is { Count: > 0 }) ||
                (HeartRateColumns is { Count: > 0 }) ||
                (SpO2Columns is { Count: > 0 }) ||
                (StepsColumns is { Count: > 0 });

            if (hasColumnSelection)
                throw new ArgumentException(
                    "Column selection (SleepColumns, HeartRateColumns, SpO2Columns, StepsColumns) " +
                    "cannot be used when IncludeHeader is false because the output would be ambiguous.",
                    nameof(IncludeHeader));
        }

        ValidateColumnNames(SleepColumns, ValidSleepColumns, nameof(SleepColumns));
        ValidateColumnNames(HeartRateColumns, ValidHeartRateColumns, nameof(HeartRateColumns));
        ValidateColumnNames(SpO2Columns, ValidSpO2Columns, nameof(SpO2Columns));
        ValidateColumnNames(StepsColumns, ValidStepsColumns, nameof(StepsColumns));
    }

    private static void ValidateColumnNames(
        IReadOnlyList<string>? columns,
        HashSet<string> validNames,
        string paramName)
    {
        if (columns is null or { Count: 0 })
            return;

        foreach (string col in columns)
        {
            if (!validNames.Contains(col))
                throw new ArgumentException(
                    $"Unrecognised column name '{col}' in {paramName}. " +
                    $"Valid names: {string.Join(", ", validNames)}.",
                    paramName);
        }
    }
}
