using System.Collections.Generic;

namespace Emby.AiSubtitle.Subtitles
{
    public enum SubtitleFormat
    {
        Srt,
        Vtt,
        Ass
    }

    public class SubtitleCue
    {
        /// <summary>从 1 开始的序号，也是发给模型用于对应条目的 id。</summary>
        public int Id { get; set; }

        /// <summary>SRT 时间行，如 00:00:01,000 --> 00:00:03,000。</summary>
        public string Timing { get; set; }

        /// <summary>字幕文本，可能包含 \n 表示换行。</summary>
        public string Text { get; set; }

        public bool IsCompleted { get; set; }
    }

    public class SubtitleDocument
    {
        public SubtitleFormat Format { get; set; }

        public List<SubtitleCue> Cues { get; set; } = new List<SubtitleCue>();
    }
}
