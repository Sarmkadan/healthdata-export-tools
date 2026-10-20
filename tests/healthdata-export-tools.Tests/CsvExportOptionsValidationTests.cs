#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using FluentAssertions;
using HealthDataExportTools.Services;
using Xunit;

namespace HealthDataExportTools.Tests;

/// <summary>
/// Tests for <see cref="CsvExportOptions"/> configuration validation covering
/// delimiter, encoding, file name pattern, and header/column consistency rules.
/// </summary>
public sealed class CsvExportOptionsValidationTests
{
    // -----------------------------------------------------------------------
    // Valid configuration
    // -----------------------------------------------------------------------

    [Fact]
    public void Validate_DefaultOptions_DoesNotThrow()
    {
        var options = new CsvExportOptions();
        var act = () => options.Validate();
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(',')]
    [InlineData(';')]
    [InlineData('|')]
    [InlineData('#')]
    public void Validate_ValidDelimiter_DoesNotThrow(char delimiter)
    {
        var options = new CsvExportOptions { Delimiter = delimiter };
        var act = () => options.Validate();
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidatingConstructor_ValidSettings_CreatesInstance()
    {
        var options = new CsvExportOptions(',', "utf-8", "export_{type}", includeHeader: true);
        options.Delimiter.Should().Be(',');
        options.EncodingName.Should().Be("utf-8");
        options.FileNamePattern.Should().Be("export_{type}");
        options.IncludeHeader.Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Delimiter validation
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(' ')]
    [InlineData('\t')]
    [InlineData('\n')]
    [InlineData('\r')]
    public void Validate_WhitespaceDelimiter_ThrowsArgumentException(char delimiter)
    {
        var options = new CsvExportOptions { Delimiter = delimiter };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("Delimiter")
            .WithMessage("*non-whitespace*");
    }

    [Fact]
    public void Constructor_WhitespaceDelimiter_ThrowsArgumentException()
    {
        var act = () => new CsvExportOptions(' ', "utf-8", "{type}");
        act.Should().Throw<ArgumentException>()
            .WithParameterName("Delimiter");
    }

    // -----------------------------------------------------------------------
    // Encoding validation
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("iso-8859-1")]
    [InlineData("ascii")]
    public void Validate_ValidEncoding_DoesNotThrow(string encoding)
    {
        var options = new CsvExportOptions { EncodingName = encoding };
        var act = () => options.Validate();
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("not-a-real-encoding")]
    [InlineData("utf-99")]
    public void Validate_UnresolvableEncoding_ThrowsArgumentException(string encoding)
    {
        var options = new CsvExportOptions { EncodingName = encoding };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("EncodingName")
            .WithMessage("*not a recognised encoding*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyOrWhitespaceEncoding_ThrowsArgumentException(string encoding)
    {
        var options = new CsvExportOptions { EncodingName = encoding };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("EncodingName");
    }

    // -----------------------------------------------------------------------
    // File name pattern validation
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("{type}")]
    [InlineData("export")]
    [InlineData("health-data_{type}_2024")]
    public void Validate_ValidFileNamePattern_DoesNotThrow(string pattern)
    {
        var options = new CsvExportOptions { FileNamePattern = pattern };
        var act = () => options.Validate();
        act.Should().NotThrow();
    }

    [Fact]
    public void Validate_EmptyFileNamePattern_ThrowsArgumentException()
    {
        var options = new CsvExportOptions { FileNamePattern = "" };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("FileNamePattern")
            .WithMessage("*must not be null or empty*");
    }

    [Fact]
    public void Validate_FileNamePatternWithInvalidChars_ThrowsArgumentException()
    {
        // NUL char is always invalid in file names
        var options = new CsvExportOptions { FileNamePattern = "test\0file" };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("FileNamePattern")
            .WithMessage("*invalid path character*");
    }

    // -----------------------------------------------------------------------
    // Header / column consistency
    // -----------------------------------------------------------------------

    [Fact]
    public void Validate_IncludeHeaderTrue_WithColumnSelection_DoesNotThrow()
    {
        var options = new CsvExportOptions
        {
            IncludeHeader = true,
            SleepColumns = new[] { "Date", "Duration" }
        };
        var act = () => options.Validate();
        act.Should().NotThrow();
    }

    [Fact]
    public void Validate_IncludeHeaderFalse_WithNoColumnSelection_DoesNotThrow()
    {
        var options = new CsvExportOptions { IncludeHeader = false };
        var act = () => options.Validate();
        act.Should().NotThrow();
    }

    [Fact]
    public void Validate_IncludeHeaderFalse_WithSleepColumns_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            IncludeHeader = false,
            SleepColumns = new[] { "Date", "Duration" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("IncludeHeader")
            .WithMessage("*Column selection*cannot be used when IncludeHeader is false*");
    }

    [Fact]
    public void Validate_IncludeHeaderFalse_WithHeartRateColumns_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            IncludeHeader = false,
            HeartRateColumns = new[] { "Date", "AvgBpm" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("IncludeHeader");
    }

    [Fact]
    public void Validate_IncludeHeaderFalse_WithSpO2Columns_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            IncludeHeader = false,
            SpO2Columns = new[] { "Date" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("IncludeHeader");
    }

    [Fact]
    public void Validate_IncludeHeaderFalse_WithStepsColumns_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            IncludeHeader = false,
            StepsColumns = new[] { "Steps" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("IncludeHeader");
    }

    // -----------------------------------------------------------------------
    // Unrecognised column names
    // -----------------------------------------------------------------------

    [Fact]
    public void Validate_UnrecognisedSleepColumn_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            SleepColumns = new[] { "Date", "NonExistentColumn" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("SleepColumns")
            .WithMessage("*Unrecognised column name 'NonExistentColumn'*");
    }

    [Fact]
    public void Validate_UnrecognisedHeartRateColumn_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            HeartRateColumns = new[] { "FakeColumn" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("HeartRateColumns")
            .WithMessage("*Unrecognised column name 'FakeColumn'*");
    }

    [Fact]
    public void Validate_UnrecognisedSpO2Column_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            SpO2Columns = new[] { "Bogus" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("SpO2Columns")
            .WithMessage("*Unrecognised column name 'Bogus'*");
    }

    [Fact]
    public void Validate_UnrecognisedStepsColumn_ThrowsArgumentException()
    {
        var options = new CsvExportOptions
        {
            StepsColumns = new[] { "InvalidCol" }
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("StepsColumns")
            .WithMessage("*Unrecognised column name 'InvalidCol'*");
    }

    [Fact]
    public void Validate_ValidColumnNames_CaseInsensitive_DoesNotThrow()
    {
        var options = new CsvExportOptions
        {
            SleepColumns = new[] { "date", "DURATION", "Score" },
            HeartRateColumns = new[] { "DATE", "avgbpm" },
            SpO2Columns = new[] { "AvgPercentage" },
            StepsColumns = new[] { "steps", "CALORIES" }
        };
        var act = () => options.Validate();
        act.Should().NotThrow();
    }

    // -----------------------------------------------------------------------
    // Multiple violations - first one wins
    // -----------------------------------------------------------------------

    [Fact]
    public void Validate_MultipleViolations_ThrowsOnFirstCheck()
    {
        // Delimiter is checked first, so even with a bad encoding it should fail on delimiter
        var options = new CsvExportOptions
        {
            Delimiter = ' ',
            EncodingName = "nope"
        };
        var act = () => options.Validate();
        act.Should().Throw<ArgumentException>()
            .WithParameterName("Delimiter");
    }
}
