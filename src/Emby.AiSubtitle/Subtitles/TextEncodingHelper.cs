using System;
using System.Text;

namespace Emby.AiSubtitle.Subtitles
{
    public static class TextEncodingHelper
    {
        static TextEncodingHelper()
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            }
            catch
            {
                // 忽略注册失败，后续仍可按 UTF-8 解码
            }
        }

        /// <summary>按 BOM / 严格 UTF-8 / GB18030 顺序解码字幕文件字节。</summary>
        public static string Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return string.Empty;

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch
            {
                // 不是 UTF-8，继续尝试常见的中文编码
            }

            try
            {
                var gb = Encoding.GetEncoding(54936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                return gb.GetString(bytes);
            }
            catch
            {
                // 最后退回宽松 UTF-8
                return Encoding.UTF8.GetString(bytes);
            }
        }
    }
}
