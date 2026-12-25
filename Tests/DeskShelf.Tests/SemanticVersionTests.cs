using Xunit;

namespace DeskShelf.Tests
{
    public class SemanticVersionTests
    {
        [Theory]
        [InlineData("v0.1.1", 0, 1, 1, "0.1.1")]
        [InlineData("0.2.0-beta.1", 0, 2, 0, "0.2.0-beta.1")]
        [InlineData("1.2+build.123", 1, 2, 0, "1.2.0")]
        [InlineData("V2", 2, 0, 0, "2.0.0")]
        public void TryParseValidVersions(string input, int major, int minor, int patch, string expectedString)
        {
            Assert.True(SemanticVersion.TryParse(input, out var version));
            Assert.NotNull(version);
            Assert.Equal(major, version!.Major);
            Assert.Equal(minor, version.Minor);
            Assert.Equal(patch, version.Patch);
            Assert.Equal(expectedString, version.ToString());
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("v")]
        [InlineData("1.2.3.4")]
        [InlineData("1.2-")]
        [InlineData("abc")]
        public void TryParseRejectsInvalidVersions(string input)
        {
            Assert.False(SemanticVersion.TryParse(input, out var version));
            Assert.Null(version);
        }

        [Theory]
        [InlineData("0.1.0", "0.1.1")]
        [InlineData("0.1.9", "0.2.0")]
        [InlineData("0.2.0-beta.1", "0.2.0")]
        [InlineData("0.2.0-beta.2", "0.2.0-beta.10")]
        [InlineData("0.2.0-1", "0.2.0-alpha")]
        [InlineData("0.2.0-alpha", "0.2.0-alpha.1")]
        public void CompareToOrdersVersionsCorrectly(string lower, string higher)
        {
            Assert.True(SemanticVersion.TryParse(lower, out var v1));
            Assert.True(SemanticVersion.TryParse(higher, out var v2));
            Assert.True(v1! < v2!);
            Assert.True(v2! > v1!);
        }

        [Fact]
        public void TrimReleaseNotesTruncatesLongNotes()
        {
            string body = string.Join("\n", new[]
            {
                "Line 1", "", "", "Line 2", "Line 3", "Line 4",
                "Line 5", "Line 6", "Line 7", "Line 8", "Line 9",
                "Line 10", "Line 11", "Line 12"
            });

            var trimmed = UpdateChecker.TrimReleaseNotes(body);
            Assert.NotNull(trimmed);
            Assert.Contains("Line 1", trimmed);
            Assert.EndsWith("…", trimmed);
        }
    }
}
