using System;
using System.Collections.Generic;
using Emby.AiSubtitle.Services;
using Emby.AiSubtitle.Tasks;
using Xunit;
namespace Emby.AiSubtitle.Tests
{
    public class AutoTranslateTaskTests
    {
        [Fact]
        public void SelectCandidates_SkipsUntranslatableAndFailedAcrossPages()
        {
            var items = new List<MediaItemInfo>
            {
                new MediaItemInfo { Id = "bad", CanTranslate = false },
                new MediaItemInfo { Id = "failed", CanTranslate = true },
                new MediaItemInfo { Id = "ok", CanTranslate = true }
            };
            var result = AutoTranslateTask.SelectCandidates(items, 1, true, x => x.Id == "failed");
            Assert.Single(result);
            Assert.Equal("ok", result[0].Id);
        }

        [Fact]
        public void SelectCandidates_AllowsUntranslatableWhenConfigured()
        {
            var items = new List<MediaItemInfo>
            {
                new MediaItemInfo { Id = "graphic", CanTranslate = false },
                new MediaItemInfo { Id = "text", CanTranslate = true }
            };
            var result = AutoTranslateTask.SelectCandidates(items, 1, false, null, false);
            Assert.Single(result);
            Assert.Equal("graphic", result[0].Id);
        }
    }
}
