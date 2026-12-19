using System.Linq;
using Emby.AiSubtitle.Subtitles;
using Xunit;

namespace Emby.AiSubtitle.Tests
{
    public class SubtitleParserTests
    {
        [Fact]
        public void ParseSrt_BasicWithMultiline()
        {
            var srt = "﻿1\r\n00:00:01,000 --> 00:00:03,500\r\nHello world\r\nSecond line\r\n\r\n2\r\n00:00:04,000 --> 00:00:06,000\r\nBye\r\n";
            var doc = SubtitleParser.Parse(srt, ".srt");

            Assert.Equal(SubtitleFormat.Srt, doc.Format);
            Assert.Equal(2, doc.Cues.Count);
            Assert.Equal(1, doc.Cues[0].Id);
            Assert.Equal("00:00:01,000 --> 00:00:03,500", doc.Cues[0].Timing);
            Assert.Equal("Hello world\nSecond line", doc.Cues[0].Text);
            Assert.Equal("Bye", doc.Cues[1].Text);
        }

        [Fact]
        public void ParseSrt_TolerantToMissingBlankLines()
        {
            var srt = "1\n00:00:01,000 --> 00:00:02,000\nA\n2\n00:00:03,000 --> 00:00:04,000\nB\n";
            var doc = SubtitleParser.Parse(srt);

            Assert.Equal(2, doc.Cues.Count);
            Assert.Equal("A", doc.Cues[0].Text);
            Assert.Equal("B", doc.Cues[1].Text);
        }

        [Fact]
        public void ParseAss_StripsTagsAndConvertsTiming()
        {
            var ass = "[Script Info]\nTitle: test\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:01.50,0:00:03.25,Default,,0,0,0,,{\\i1}Hello\\Nworld{\\i0}\nDialogue: 0,0:00:04.00,0:00:05.00,Default,,0,0,0,,Comma, text\n";
            var doc = SubtitleParser.Parse(ass, ".ass");

            Assert.Equal(SubtitleFormat.Ass, doc.Format);
            Assert.Equal(2, doc.Cues.Count);
            Assert.Equal("00:00:01,500 --> 00:00:03,250", doc.Cues[0].Timing);
            Assert.Equal("Hello\nworld", doc.Cues[0].Text);
            Assert.Equal("Comma, text", doc.Cues[1].Text);
        }

        [Fact]
        public void ParseVtt_SkipsNotesAndTags()
        {
            var vtt = "WEBVTT\n\nNOTE this is a note\n\ncue-1\n00:01.000 --> 00:03.500 align:start\n<v Speaker>Hi there</v>\n\n00:00:04.000 --> 00:00:06.000\nSecond\n";
            var doc = SubtitleParser.Parse(vtt, ".vtt");

            Assert.Equal(SubtitleFormat.Vtt, doc.Format);
            Assert.Equal(2, doc.Cues.Count);
            Assert.Equal("00:00:01,000 --> 00:00:03,500", doc.Cues[0].Timing);
            Assert.Equal("Hi there", doc.Cues[0].Text);
            Assert.Equal("Second", doc.Cues[1].Text);
        }

        [Fact]
        public void ToSrt_WritesSequentialNumbersAndCrlf()
        {
            var doc = new SubtitleDocument
            {
                Cues =
                {
                    new SubtitleCue { Id = 5, Timing = "00:00:01,000 --> 00:00:02,000", Text = "A\nB" },
                    new SubtitleCue { Id = 9, Timing = "0:00:03.50 --> 0:00:04.00", Text = "C" }
                }
            };

            var srt = SubtitleParser.ToSrt(doc);
            Assert.Contains("1\r\n00:00:01,000 --> 00:00:02,000\r\nA\r\nB\r\n\r\n", srt);
            Assert.Contains("2\r\n00:00:03,500 --> 00:00:04,000\r\nC\r\n\r\n", srt);
        }

        [Fact]
        public void SubtitleTime_ParsesFormats()
        {
            Assert.Equal(1000, SubtitleTime.ParseToMilliseconds("00:00:01,000"));
            Assert.Equal(1500, SubtitleTime.ParseToMilliseconds("0:00:01.50"));
            Assert.Equal(3500, SubtitleTime.ParseToMilliseconds("00:03.500"));
            Assert.Equal(3661500, SubtitleTime.ParseToMilliseconds("01:01:01.500"));
            Assert.Null(SubtitleTime.ParseToMilliseconds("abc"));
        }
    }

    public class LanguageHelperTests
    {
        [Theory]
        [InlineData("en", "en", true)]
        [InlineData("eng", "en", true)]
        [InlineData("zh", "zh-CN", true)]
        [InlineData("chi", "zh-CN", true)]
        [InlineData("zh-CN", "zh-CN", true)]
        [InlineData("zh-TW", "zh-CN", false)]
        [InlineData("ja", "zh-CN", false)]
        public void Matches_ChineseVariantAware(string streamLang, string target, bool expected)
        {
            Assert.Equal(expected, LanguageHelper.Matches(streamLang, target));
        }

        [Theory]
        [InlineData("zh-CN", "zh-CN")]
        [InlineData("zh_TW", "zh-TW")]
        [InlineData("en", "en")]
        [InlineData("chinese", "zh-CN")]
        [InlineData("jpn", "jpn")]
        public void GetFileLanguageToken_Normalizes(string input, string expected)
        {
            Assert.Equal(expected, LanguageHelper.GetFileLanguageToken(input));
        }

        [Theory]
        [InlineData("chi", null, null, true)]
        [InlineData("eng", "Chinese", null, true)]
        [InlineData(null, null, "简体中文", true)]
        [InlineData("zh-CN", null, null, true)]
        [InlineData("zh-Hant", null, null, true)]
        [InlineData("eng", "English", "English [SDH]", false)]
        [InlineData("fre", null, "Français", false)]
        [InlineData("zh-CN", "Chinese Simplified", null, true)]
        [InlineData(null, "Chinese Simplified", null, true)]
        [InlineData(null, null, "简中", true)]
        [InlineData(null, null, "簡體中文", true)]
        [InlineData("Chinese", null, null, true)]
        public void IsChineseSubtitle_DetectsChineseTags(string lang, string display, string title, bool expected)
        {
            Assert.Equal(expected, LanguageHelper.IsChineseSubtitle(lang, display, title));
        }

        [Fact]
        public void BuildOutputPath_UsesProviderAndLanguage()
        {
            var path = SubtitleExtractor.BuildOutputPath("/media/Movie.mkv", "zh-CN", null, "deepseek-chat");
            Assert.Equal("/media/Movie.deepseek.zh-CN.srt", path);
        }

        [Fact]
        public void BuildOutputPath_UsesAiMarkerAndLanguage()
        {
            var path = SubtitleExtractor.BuildOutputPath("/media/Movie (2020)/Movie.mkv", "zh-CN");
            Assert.Equal("/media/Movie (2020)/Movie.translated.zh-CN.srt", path);
        }
    }

    public class TextEncodingHelperTests
    {
        [Fact]
        public void Decode_Utf8BomAndGbk()
        {
            var utf8WithBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes("中文字幕")).ToArray();
            Assert.Equal("中文字幕", TextEncodingHelper.Decode(utf8WithBom));

            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            var gbk = System.Text.Encoding.GetEncoding(936).GetBytes("中文字幕测试");
            Assert.Equal("中文字幕测试", TextEncodingHelper.Decode(gbk));
        }
    }
}
