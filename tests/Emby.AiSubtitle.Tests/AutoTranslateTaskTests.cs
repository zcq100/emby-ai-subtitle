using System;
using System.Collections.Generic;
using Emby.AiSubtitle.Services;
using Emby.AiSubtitle.Tasks;
using Xunit;
namespace Emby.AiSubtitle.Tests
{
    public partial class AutoTranslateTaskTests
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

namespace Emby.AiSubtitle.Tests
{
    public partial class AutoTranslateTaskTests
    {
        [Fact]
        public void ResolveService_UsesDedicatedAutomaticTaskSettings()
        {
            var config = new Emby.AiSubtitle.Configuration.PluginConfiguration
            {
                Endpoint = "https://global.example/v1",
                ApiKey = "global-key",
                Model = "global-model",
                AutoTranslateEndpoint = "http://localhost:11434/v1",
                AutoTranslateApiKey = "local-key",
                AutoTranslateModel = "qwen-local"
            };
            var service = AutoTranslateTask.ResolveService(config);
            Assert.Equal("http://localhost:11434/v1", service.Endpoint);
            Assert.Equal("local-key", service.ApiKey);
            Assert.Equal("qwen-local", service.Model);
        }

        [Fact]
        public void ResolveService_FallsBackToGlobalSettingsWhenDedicatedValuesAreEmpty()
        {
            var config = new Emby.AiSubtitle.Configuration.PluginConfiguration
            {
                Endpoint = "https://global.example/v1",
                ApiKey = "global-key",
                Model = "global-model",
                AutoTranslateEndpoint = " ",
                AutoTranslateApiKey = "",
                AutoTranslateModel = ""
            };
            var service = AutoTranslateTask.ResolveService(config);
            Assert.Equal(config.Endpoint, service.Endpoint);
            Assert.Equal(config.ApiKey, service.ApiKey);
            Assert.Equal(config.Model, service.Model);
        }
    }
}
