using System;
using System.Collections.Generic;
using System.Text.Json;
using Emby.AiSubtitle.Services;
using Xunit;

namespace Emby.AiSubtitle.Tests
{
    public partial class JobPersistenceTests
    {
        [Fact]
        public void TranslationJob_SerializesAndDeserializesWithLogAndTokens()
        {
            var job = new TranslationJob
            {
                Id = "abc123",
                ItemId = Guid.NewGuid().ToString(),
                ItemName = "Test Movie",
                TargetLanguage = "zh-CN",
                Status = "completed",
                PromptTokens = 100,
                CompletionTokens = 50,
                TotalTokens = 150,
                CreatedAt = DateTime.UtcNow.AddMinutes(-2),
                StartedAt = DateTime.UtcNow.AddMinutes(-2),
                CompletedAt = DateTime.UtcNow,
                Log = new List<string> { "10:00:00 任务开始", "10:00:05 任务完成" }
            };

            var json = JsonSerializer.Serialize(new List<TranslationJob> { job });
            var list = JsonSerializer.Deserialize<List<TranslationJob>>(json);

            Assert.Single(list);
            var restored = list[0];
            Assert.Equal("abc123", restored.Id);
            Assert.Equal(150, restored.TotalTokens);
            Assert.Equal(2, restored.Log.Count);
            Assert.Equal("10:00:00 任务开始", restored.Log[0]);
            Assert.NotNull(restored.StartedAt);
        }
        [Fact]
        public void TranslationJob_PersistsOutputFingerprint()
        {
            var job = new TranslationJob { Id = "fingerprint", OutputPath = "/tmp/a.srt", OutputSha256 = "abc123" };
            var restored = JsonSerializer.Deserialize<TranslationJob>(JsonSerializer.Serialize(job));
            Assert.Equal("abc123", restored.OutputSha256);
            Assert.Equal("/tmp/a.srt", restored.OutputPath);
        }

        [Fact]
        public void TranslationJob_DefaultStatusIsQueued()
        {
            Assert.Equal("queued", new TranslationJob().Status);
        }

}
}

namespace Emby.AiSubtitle.Tests
{
    public class TranslationManagerIntegrationTests
    {
        [Fact]
        public void CanDeleteOutput_RejectsFileReplacedByNewJob()
        {
            var path = System.IO.Path.GetTempFileName();
            try
            {
                System.IO.File.WriteAllText(path, "new output");
                Assert.False(TranslationManager.CanDeleteOutput(path, "old-fingerprint"));
                Assert.False(TranslationManager.CanDeleteOutput(path, null));
            }
            finally { System.IO.File.Delete(path); }
        }
    }
}

namespace Emby.AiSubtitle.Tests
{
    public partial class JobPersistenceTests
    {
        [Fact]
        public void TranslationManager_MigratesLegacyJsonToSqlite()
        {
            var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aisubtitle-test-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            var dbPath = System.IO.Path.Combine(directory, "jobs.db");
            var legacyPath = System.IO.Path.Combine(directory, "jobs.json");
            try
            {
                var job = new TranslationJob { Id = "legacy-1", ItemName = "旧任务", Status = "completed", CreatedAt = DateTime.UtcNow };
                System.IO.File.WriteAllText(legacyPath, JsonSerializer.Serialize(new List<TranslationJob> { job }));
                var manager = new TranslationManager(null, () => new Emby.AiSubtitle.Configuration.PluginConfiguration(), null, dbPath);
                Assert.NotNull(manager.GetJob("legacy-1"));
                var reloaded = new TranslationManager(null, () => new Emby.AiSubtitle.Configuration.PluginConfiguration(), null, dbPath);
                Assert.NotNull(reloaded.GetJob("legacy-1"));
            }
            finally { if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true); }
        }
    }
}
