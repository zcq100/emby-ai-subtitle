using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Emby.AiSubtitle.Services
{
    /// <summary>持久化的忽略清单：item:&lt;id&gt; 或 series:&lt;id/name&gt;。</summary>
    public class IgnoreList
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly string _storagePath;
        private readonly object _lock = new object();
        private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly MediaBrowser.Model.Logging.ILogger _logger;

        public IgnoreList(string storagePath, MediaBrowser.Model.Logging.ILogger logger = null)
        {
            _storagePath = storagePath;
            _logger = logger;
            Load();
        }

        private void Load()
        {
            if (string.IsNullOrEmpty(_storagePath) || !File.Exists(_storagePath))
                return;

            try
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_storagePath, Encoding.UTF8));
                if (list == null)
                    return;
                lock (_lock)
                {
                    foreach (var key in list)
                    {
                        if (!string.IsNullOrWhiteSpace(key))
                            _keys.Add(key.Trim());
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Warn("AI Subtitle: 读取忽略清单失败: " + ex.Message);
            }
        }

        public bool Contains(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return false;
            lock (_lock)
            {
                return _keys.Contains(key.Trim());
            }
        }

        public List<string> GetAll()
        {
            lock (_lock)
            {
                return _keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        public void Set(string key, bool ignored)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;
            lock (_lock)
            {
                if (ignored)
                    _keys.Add(key.Trim());
                else
                    _keys.Remove(key.Trim());
                SaveLocked();
            }
        }

        private void SaveLocked()
        {
            if (string.IsNullOrEmpty(_storagePath))
                return;

            try
            {
                var directory = Path.GetDirectoryName(_storagePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);
                var json = JsonSerializer.Serialize(_keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(), JsonOptions);
                var tempPath = _storagePath + ".tmp";
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                if (File.Exists(_storagePath))
                    File.Delete(_storagePath);
                File.Move(tempPath, _storagePath);
            }
            catch (Exception ex)
            {
                _logger?.Warn("AI Subtitle: 保存忽略清单失败: " + ex.Message);
            }
        }
    }
}
