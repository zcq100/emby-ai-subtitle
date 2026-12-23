using Emby.AiSubtitle.Configuration;
using Emby.AiSubtitle.Subtitles;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Emby.AiSubtitle.Tests
{
    public class SubtitleSelectionTests
    {
        private static MediaStream Track(int index, string language, bool forced = false, bool external = false) =>
            new MediaStream
            {
                Type = MediaStreamType.Subtitle, Codec = "srt", Index = index,
                Language = language, IsForced = forced, IsExternal = external
            };

        [Theory]
        [InlineData("eng")]
        [InlineData("en-US")]
        [InlineData("en")]
        public void AutomaticPrefersEnglishOverExternalTracks(string language)
        {
            var source = new MediaSourceInfo
            {
                MediaStreams = new() { Track(1, "fr", external: true), Track(2, language), Track(3, "en", forced: true, external: true) }
            };
            Assert.Equal(2, SubtitleExtractor.PickSourceStream(source, "zh-CN", null, null).Index);
            Assert.Equal(1, SubtitleExtractor.PickSourceStream(source, "en", null, null).Index);
        }

        [Fact]
        public void ForcedRequiresExplicitSelection()
        {
            var forced = Track(0, "eng", forced: true);
            var source = new MediaSourceInfo { MediaStreams = new() { forced } };
            Assert.Null(SubtitleExtractor.PickSourceStream(source, "zh", null, null));
            Assert.Same(forced, SubtitleExtractor.PickSourceStream(source, "zh", null, 0));
        }

        [Fact]
        public void BatchConcurrencyDefaultsToFiveAndRespectsSavedValues()
        {
            var config = new PluginConfiguration();
            Assert.Equal(3, config.JobConcurrency);
            Assert.Equal(5, new TranslationOptions().Concurrency);
            Assert.Equal(5, TranslationOptions.FromConfiguration(config).Concurrency);
            config.TaskConcurrency = 2;
            Assert.Equal(2, TranslationOptions.FromConfiguration(config).Concurrency);
            config.TaskConcurrency = 0;
            Assert.Equal(5, TranslationOptions.FromConfiguration(config).Concurrency);
        }
    }
}
