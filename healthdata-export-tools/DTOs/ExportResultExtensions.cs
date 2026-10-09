#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace HealthDataExportTools.DTOs;

/// <summary>
/// Additional helpers for <see cref="ExportResultDto"/> and its <see cref="ExportedFile"/> entries.
/// Complements <see cref="ExportResultDtoExtensions"/>; does not duplicate it.
/// </summary>
public static class ExportResultExtensions
{
    /// <summary>
    /// Sums the file sizes of all generated files.
    /// </summary>
    /// <param name="result">The export result.</param>
    /// <returns>Total size in bytes across <see cref="ExportResultDto.GeneratedFiles"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="result"/> is null.</exception>
    public static long GetTotalGeneratedFileSizeBytes(this ExportResultDto result)
    {
        ArgumentNullException.ThrowIfNull(result);

        long total = 0;
        foreach (ExportedFile file in result.GeneratedFiles)
        {
            total += file.FileSizeBytes;
        }

        return total;
    }

    /// <summary>
    /// Sums the record counts of all generated files.
    /// </summary>
    /// <param name="result">The export result.</param>
    /// <returns>Total record count across <see cref="ExportResultDto.GeneratedFiles"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="result"/> is null.</exception>
    public static int GetTotalGeneratedRecordCount(this ExportResultDto result)
    {
        ArgumentNullException.ThrowIfNull(result);

        int total = 0;
        foreach (ExportedFile file in result.GeneratedFiles)
        {
            total += file.RecordCount;
        }

        return total;
    }

    /// <summary>
    /// Returns generated files whose format matches the given name (case-insensitive).
    /// </summary>
    /// <param name="result">The export result.</param>
    /// <param name="format">Format name, for example "csv" or "json".</param>
    /// <returns>Matching files; empty list if none match.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="result"/> or <paramref name="format"/> is null.</exception>
    public static IReadOnlyList<ExportedFile> GetFilesByFormat(this ExportResultDto result, string format)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(format);

        List<ExportedFile> matches = new();
        foreach (ExportedFile file in result.GeneratedFiles)
        {
            if (string.Equals(file.Format, format, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(file);
            }
        }

        return matches;
    }

    /// <summary>
    /// Joins all error messages into a single multi-line string.
    /// </summary>
    /// <param name="result">The export result.</param>
    /// <returns>Errors separated by newlines, or an empty string if there are none.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="result"/> is null.</exception>
    public static string GetErrorSummary(this ExportResultDto result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Errors.Count == 0 ? string.Empty : string.Join(Environment.NewLine, result.Errors);
    }

    /// <summary>
    /// Returns a one-line human-readable summary of the export, for logs and CLI output.
    /// </summary>
    /// <param name="result">The export result.</param>
    /// <returns>Summary such as "Completed: 1200 records, 3.40 MB, 2 file(s), 1.25s".</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="result"/> is null.</exception>
    public static string ToSummaryLine(this ExportResultDto result)
    {
        ArgumentNullException.ThrowIfNull(result);

        long sizeBytes = result.OutputSizeBytes > 0
            ? result.OutputSizeBytes
            : result.GetTotalGeneratedFileSizeBytes();

        return string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "{0}: {1} records, {2}, {3} file(s), {4:F2}s",
            result.Status,
            result.RecordsExported,
            FormatBytes(sizeBytes),
            result.GeneratedFiles.Count,
            result.DurationSeconds);
    }

    private static string FormatBytes(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB" };
        double size = bytes;
        int order = 0;

        while (size >= 1024 && order < sizes.Length - 1)
        {
            order++;
            size /= 1024;
        }

        return $"{size:F2} {sizes[order]}";
    }
}
