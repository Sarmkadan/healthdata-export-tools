#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using HealthDataExportTools.Utilities;
using Xunit;

namespace HealthDataExportTools.Tests
{
    public class PathTraversalValidatorTests
    {
        private static readonly string Root =
            Path.Combine(Path.GetTempPath(), "pathtraversal-validator-tests");

        [Fact]
        public void ValidatePath_DotSlashPrefix_IsAccepted()
        {
            var result = PathTraversalValidator.ValidatePath("./out");

            result.Should().Be(Path.GetFullPath("./out"));
        }

        [Fact]
        public void ValidatePath_DoubleDotInsideFileName_IsAccepted()
        {
            var result = PathTraversalValidator.ValidatePath("a..b.csv");

            result.Should().Be(Path.GetFullPath("a..b.csv"));
        }

        [Fact]
        public void ValidatePath_ParentSegmentWithoutBase_IsRejected()
        {
            var act = () => PathTraversalValidator.ValidatePath("../x");

            act.Should().Throw<PathTraversalException>();
        }

        [Theory]
        [InlineData("%2E%2E/x")]
        [InlineData("%2e%2e/x")]
        [InlineData("%2E%2e/x")]
        public void ValidatePath_EncodedTraversalInAnyCase_IsRejected(string path)
        {
            var act = () => PathTraversalValidator.ValidatePath(path);

            act.Should().Throw<PathTraversalException>();
        }

        [Fact]
        public void ValidatePath_FileInsideBaseDirectory_IsAccepted()
        {
            var baseDirectory = Path.Combine(Root, "base");

            var result = PathTraversalValidator.ValidatePath(Path.Combine(baseDirectory, "f.csv"), baseDirectory);

            result.Should().Be(Path.GetFullPath(Path.Combine(baseDirectory, "f.csv")));
        }

        [Fact]
        public void ValidatePath_ParentSegmentEscapingBase_IsRejected()
        {
            var baseDirectory = Path.Combine(Root, "base");

            var act = () => PathTraversalValidator.ValidatePath(Path.Combine(baseDirectory, "..", "x"), baseDirectory);

            act.Should().Throw<PathTraversalException>();
        }

        [Fact]
        public void ValidatePath_SiblingWithBasePrefix_IsRejected()
        {
            var baseDirectory = Path.Combine(Root, "base");
            var sibling = Path.Combine(Root, "base-evil", "f");

            var act = () => PathTraversalValidator.ValidatePath(sibling, baseDirectory);

            act.Should().Throw<PathTraversalException>();
        }

        [Fact]
        public void ValidatePath_BaseDirectoryDifferingOnlyInCase_IsRejectedOnLinux()
        {
            // Case-insensitive comparison only applies on Windows; this check is meaningful on Linux.
            if (!OperatingSystem.IsLinux())
            {
                return;
            }

            var baseDirectory = Path.Combine(Root, "out");
            var casedPath = Path.Combine(Root, "Out", "f.csv");

            var act = () => PathTraversalValidator.ValidatePath(casedPath, baseDirectory);

            act.Should().Throw<PathTraversalException>();
        }
    }
}
