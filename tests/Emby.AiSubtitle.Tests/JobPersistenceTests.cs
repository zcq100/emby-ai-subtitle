using System;
using System.Collections.Generic;
using System.Text.Json;
using Emby.AiSubtitle.Services;
using Xunit;

namespace Emby.AiSubtitle.Tests
{
    public class JobPersistenceTests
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
    }
}
