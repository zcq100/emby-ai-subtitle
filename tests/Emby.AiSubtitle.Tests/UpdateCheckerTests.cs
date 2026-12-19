using Emby.AiSubtitle.Services;
using Xunit;

namespace Emby.AiSubtitle.Tests
{
    public class UpdateCheckerTests
    {
        [Theory]
        [InlineData("v1.1.2", "1.1.1", true)]
        [InlineData("1.1.2", "1.1.1", true)]
        [InlineData("v1.2", "1.1.9", true)]
        [InlineData("v1.1.1", "1.1.1", false)]
        [InlineData("v1.0.0", "1.1.1", false)]
        [InlineData("v1.2.0-beta", "1.1.1", true)]
        public void IsNewerVersion_ComparesVersions(string latest, string current, bool expected)
        {
            Assert.Equal(expected, UpdateChecker.IsNewerVersion(latest, current));
        }

        [Fact]
        public void NormalizeVersion_StripsPrefixAndSuffix()
        {
            Assert.Equal("1.1.2", UpdateChecker.NormalizeVersion("v1.1.2"));
            Assert.Equal("1.2.0", UpdateChecker.NormalizeVersion("v1.2.0-beta+build"));
            Assert.Equal("0.0.0", UpdateChecker.NormalizeVersion(""));
        }
    }
}
