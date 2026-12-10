#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =====================================================================

using System.IO;
using HealthDataExportTools.Exceptions;

namespace HealthDataExportTools.Utilities;

/// <summary>
/// Provides validation for file paths to prevent path traversal attacks.
/// Ensures that file paths stay within expected directories. Paths without a base directory
/// may not contain '..' segments; with a base directory, the fully resolved path must lie inside it.
/// </summary>
public static class PathTraversalValidator
{
    /// <summary>
    /// Validates that a path does not contain path traversal sequences.
    /// </summary>
    /// <param name="path">The path to validate. Cannot be null or empty.</param>
    /// <param name="baseDirectory">Optional base directory to check against. If provided,
    /// the resolved path must be within this directory.</param>
    /// <returns>The validated and normalized path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or contains only whitespace.</exception>
    /// <exception cref="PathTraversalException">Path contains traversal sequences or is outside the allowed directory.</exception>
    public static string ValidatePath(string path, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path cannot be empty or whitespace.", nameof(path));
        }


        // Normalize path separators
        var normalizedPath = path.Replace('\\', Path.DirectorySeparatorChar);

        // Reject URL-encoded dots and separators regardless of case (%2E%2E, %2e%2e, ...)
        if (normalizedPath.Contains("%2e", StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Contains("%2f", StringComparison.OrdinalIgnoreCase))
        {
            throw new PathTraversalException(
                "Path contains URL-encoded traversal sequences which are not allowed.",
                path);
        }

        // Without a base directory there is nothing to resolve against, so reject literal '..' segments.
        // Names that merely contain dots ("a..b.csv") or a leading "./" are allowed.
        // With a base directory, the resolved-path check below is the decision.
        if (baseDirectory == null &&
            normalizedPath.Split('/', '\\').Any(segment => segment == ".."))
        {
            throw new PathTraversalException(
                "Path contains '..' segments which are not allowed.",
                path);
        }

        // Resolve to absolute path for validation
        string absolutePath;
        try
        {
            absolutePath = Path.GetFullPath(normalizedPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new PathTraversalException(
                "Path is invalid or too long.",
                path,
                ex);
        }

        // Validate against base directory if provided
        if (baseDirectory != null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);

            string absoluteBaseDirectory;
            try
            {
                absoluteBaseDirectory = Path.GetFullPath(baseDirectory);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new PathTraversalException(
                    "Base directory is invalid or too long.",
                    baseDirectory,
                    ex);
            }

            // Path.GetRelativePath compares case-sensitively on Linux/macOS and case-insensitively on
            // Windows, matching the file system. A result that climbs out of the base (".." segment)
            // or is rooted (different drive on Windows) means the path escapes the base directory.
            // Sibling prefixes such as "/base-evil" are caught because they resolve to "../base-evil".
            var relativePath = Path.GetRelativePath(absoluteBaseDirectory, absolutePath);
            var parentPrefix = ".." + Path.DirectorySeparatorChar;
            if (Path.IsPathRooted(relativePath) ||
                relativePath == ".." ||
                relativePath.StartsWith(parentPrefix, StringComparison.Ordinal))
            {
                throw new PathTraversalException(
                    $"Path '{path}' resolves to '{absolutePath}' which is outside the allowed directory '{baseDirectory}'.",
                    path);
            }

            // Ensure path ends with directory separator when it denotes a directory
            if (!absolutePath.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                // If path is a directory, add separator
                if (Directory.Exists(absolutePath) || normalizedPath.EndsWith("/") || normalizedPath.EndsWith("\\"))
                {
                    absolutePath += Path.DirectorySeparatorChar;
                }
            }
        }

        return absolutePath;
    }

    /// <summary>
    /// Validates that a directory path does not contain path traversal sequences.
    /// </summary>
    /// <param name="directoryPath">The directory path to validate. Cannot be null or empty.</param>
    /// <param name="baseDirectory">Optional base directory to check against.</param>
    /// <returns>The validated and normalized directory path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="directoryPath"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="directoryPath"/> is empty or contains only whitespace.</exception>
    /// <exception cref="PathTraversalException">Path contains traversal sequences or is outside the allowed directory.</exception>
    public static string ValidateDirectoryPath(string directoryPath, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(directoryPath);

        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            throw new ArgumentException("Directory path cannot be empty or whitespace.", nameof(directoryPath));
        }

        // Ensure directory path ends with separator for consistent validation
        var pathToValidate = directoryPath;
        if (!pathToValidate.EndsWith("/") && !pathToValidate.EndsWith("\\"))
        {
            pathToValidate += Path.DirectorySeparatorChar;
        }

        var validatedPath = ValidatePath(pathToValidate, baseDirectory);

        return validatedPath;
    }

    /// <summary>
    /// Validates that a file path does not contain path traversal sequences.
    /// </summary>
    /// <param name="filePath">The file path to validate. Cannot be null or empty.</param>
    /// <param name="baseDirectory">Optional base directory to check against.</param>
    /// <returns>The validated and normalized file path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="filePath"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="filePath"/> is empty or contains only whitespace.</exception>
    /// <exception cref="PathTraversalException">Path contains traversal sequences or is outside the allowed directory.</exception>
    public static string ValidateFilePath(string filePath, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(filePath);

        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be empty or whitespace.", nameof(filePath));
        }

        var validatedPath = ValidatePath(filePath, baseDirectory);

        return validatedPath;
    }
}

/// <summary>
/// Exception thrown when path traversal is detected.
/// </summary>
public sealed class PathTraversalException : HealthDataException
{
    /// <summary>
    /// The invalid path that triggered the exception.
    /// </summary>
    public string? InvalidPath { get; }

    /// <summary>
    /// Initialize a new instance of PathTraversalException
    /// </summary>
    /// <param name="message">Error message.</param>
    /// <param name="invalidPath">The invalid path.</param>
    public PathTraversalException(string message, string? invalidPath)
        : base(message, "PATH_TRAVERSAL_ERROR")
    {
        InvalidPath = invalidPath;
        ContextData = new() { { "InvalidPath", invalidPath ?? string.Empty } };
    }

    /// <summary>
    /// Initialize with inner exception
    /// </summary>
    /// <param name="message">Error message.</param>
    /// <param name="invalidPath">The invalid path.</param>
    /// <param name="innerException">Inner exception.</param>
    public PathTraversalException(string message, string? invalidPath, Exception innerException)
        : base(message, innerException)
    {
        ErrorCode = "PATH_TRAVERSAL_ERROR";
        InvalidPath = invalidPath;
        ContextData = new() { { "InvalidPath", invalidPath ?? string.Empty } };
    }
}