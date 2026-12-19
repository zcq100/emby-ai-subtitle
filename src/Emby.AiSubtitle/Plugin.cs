using System;
using System.Collections.Generic;
using Emby.AiSubtitle.Configuration;
using Emby.AiSubtitle.Services;
using MediaBrowser.Common;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Emby.AiSubtitle
{
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
    {
        public const string PluginName = "AI Subtitle";

        public static Plugin Instance { get; private set; }

        public override Guid Id => new Guid("B3A6E2C1-7D4F-4A8B-9C5E-1F2A3B4C5D6E");

        public override string Name => PluginName;

        public override string Description => "使用 OpenAI 兼容接口，为缺少目标语言字幕的媒体 AI 翻译字幕。";

        public IApplicationHost Host { get; }

        public TranslationManager Jobs { get; }

        private readonly ILogger _logger;

        public Plugin(
            IApplicationPaths applicationPaths,
            IApplicationHost applicationHost,
            IXmlSerializer xmlSerializer,
            IServerApplicationHost serverApplicationHost,
            ILogManager logManager)
            : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
            Host = applicationHost;
            _logger = logManager != null ? logManager.GetLogger("AiSubtitle") : null;
            Jobs = new TranslationManager(applicationHost, () => Configuration, _logger);
            _logger?.Info("AI Subtitle 插件已加载。");
        }

        public IEnumerable<PluginPageInfo> GetPages()
        {
            var ns = GetType().Namespace;
            return new[]
            {
                new PluginPageInfo
                {
                    Name = "aisubtitle",
                    DisplayName = "AI 字幕翻译",
                    EmbeddedResourcePath = ns + ".Configuration.ConfigPage.html",
                    EnableInMainMenu = true,
                    MenuSection = "server",
                    MenuIcon = "subtitles"
                },
                new PluginPageInfo
                {
                    Name = "aisubtitlejs",
                    EmbeddedResourcePath = ns + ".Configuration.ConfigPage.js",
                    EnableInMainMenu = false,
                    IsMainConfigPage = false
                },
                new PluginPageInfo
                {
                    Name = "aisubtitletranslate",
                    DisplayName = "AI 字幕翻译管理",
                    EmbeddedResourcePath = ns + ".Configuration.TranslatePage.html",
                    EnableInMainMenu = true,
                    MenuSection = "server",
                    MenuIcon = "translate"
                },
                new PluginPageInfo
                {
                    Name = "aisubtitletranslatejs",
                    EmbeddedResourcePath = ns + ".Configuration.TranslatePage.js",
                    EnableInMainMenu = false,
                    IsMainConfigPage = false
                }
            };
        }
    }
}
