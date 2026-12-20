using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Emby.AiSubtitle.Configuration;
using Emby.AiSubtitle.Services;
using MediaBrowser.Common;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Emby.AiSubtitle
{
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasThumbImage
    {
        public const string PluginName = "AI 字幕";

        public static Plugin Instance { get; private set; }

        public override Guid Id => new Guid("B3A6E2C1-7D4F-4A8B-9C5E-1F2A3B4C5D6E");

        public override string Name => PluginName;

        public override string Description => "使用 OpenAI 兼容接口，为缺少目标语言字幕的媒体 AI 翻译字幕并生成外挂字幕。作者：zcq100";

        public IApplicationHost Host { get; }

        public TranslationManager Jobs { get; }

        public IgnoreList IgnoreList { get; }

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
            LoadSqliteDependencies();
            var jobsStoragePath = Path.Combine(applicationPaths.PluginConfigurationsPath, "Emby.AiSubtitle.jobs.db");
            Jobs = new TranslationManager(applicationHost, () => Configuration, _logger, jobsStoragePath);
            var ignoreStoragePath = Path.Combine(applicationPaths.PluginConfigurationsPath, "Emby.AiSubtitle.ignored.json");
            IgnoreList = new IgnoreList(ignoreStoragePath, _logger);
            _logger?.Info("AI 字幕插件已加载。");
        }

        private static void LoadSqliteDependencies()
        {
            var directory = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            if (string.IsNullOrEmpty(directory)) return;
            var names = new[] { "SQLitePCLRaw.core.dll", "SQLitePCLRaw.batteries_v2.dll", "SQLitePCLRaw.provider.e_sqlite3.dll", "Microsoft.Data.Sqlite.dll" };
            foreach (var name in names)
            {
                var path = Path.Combine(directory, name);
                if (!File.Exists(path)) continue;
                try { Assembly.LoadFrom(path); } catch { }
            }
            SQLitePCL.Batteries.Init();
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_e_sqlite3());
        }

        public IEnumerable<PluginPageInfo> GetPages()
        {
            var ns = GetType().Namespace;
            return new[]
            {
                new PluginPageInfo
                {
                    Name = "aisubtitle",
                    DisplayName = "AI 字幕",
                    EmbeddedResourcePath = ns + ".Configuration.MainPage.html",
                    EnableInMainMenu = true,
                    MenuSection = "server",
                    MenuIcon = "subtitles"
                },
                new PluginPageInfo
                {
                    Name = "aisubtitlejs",
                    EmbeddedResourcePath = ns + ".Configuration.MainPage.js",
                    EnableInMainMenu = false,
                    IsMainConfigPage = false
                }
            };
        }

        public Stream GetThumbImage()
        {
            var type = GetType();
            return type.Assembly.GetManifestResourceStream(type.Namespace + ".thumb.png");
        }

        public ImageFormat ThumbImageFormat => ImageFormat.Png;
    }
}
