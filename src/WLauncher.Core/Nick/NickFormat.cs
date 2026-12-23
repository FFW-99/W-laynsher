using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WLauncher.Core.Nick
{
    /// <summary>Часть ника одного цвета. Color == null означает цвет по умолчанию.</summary>
    public sealed class NickSegment
    {
        public string Text;
        public string Color; // "#rrggbb" или null
    }

    /// <summary>
    /// Разбор цветных ников в стиле Mindustry: [red]Текст, [#ff8800]Текст, [] — сброс.
    /// Градиент — это те же коды [#rrggbb] перед каждой буквой (так их и выдаёт Mindustry-gradient).
    /// Лимит 16 символов считается только по видимому тексту.
    /// </summary>
    public static class NickFormat
    {
        public static readonly Dictionary<string, string> Named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"white","#ffffff"},{"lightgray","#bfbfbf"},{"gray","#7f7f7f"},{"darkgray","#3f3f3f"},{"black","#000000"},
            {"blue","#0000ff"},{"navy","#000080"},{"royal","#4169e1"},{"slate","#708090"},{"sky","#87ceeb"},
            {"cyan","#00ffff"},{"teal","#008080"},{"green","#00ff00"},{"acid","#7fff00"},{"lime","#32cd32"},
            {"forest","#228b22"},{"olive","#6b8e23"},{"yellow","#ffff00"},{"gold","#ffd700"},{"goldenrod","#daa520"},
            {"orange","#ffa500"},{"brown","#8b4513"},{"tan","#d2b48c"},{"brick","#b22222"},{"red","#ff0000"},
            {"scarlet","#ff341c"},{"crimson","#dc143c"},{"coral","#ff7f50"},{"salmon","#fa8072"},{"pink","#ff69b4"},
            {"magenta","#ff00ff"},{"purple","#a020f0"},{"violet","#ee82ee"},{"maroon","#b03060"},{"accent","#ffd37f"}
        };

        public const int MaxVisible = 16;

        public static List<NickSegment> Parse(string raw)
        {
            var result = new List<NickSegment>();
            if (string.IsNullOrEmpty(raw)) return result;
            string color = null;
            var sb = new StringBuilder();
            int i = 0;
            while (i < raw.Length)
            {
                char c = raw[i];
                if (c == '[')
                {
                    int end = raw.IndexOf(']', i + 1);
                    if (end > i)
                    {
                        string tag = raw.Substring(i + 1, end - i - 1).Trim();
                        string parsed;
                        if (TryColor(tag, out parsed))
                        {
                            Flush(result, sb, color);
                            color = parsed; // null для «[]» = сброс
                            i = end + 1;
                            continue;
                        }
                    }
                }
                sb.Append(c);
                i++;
            }
            Flush(result, sb, color);
            return result;
        }

        private static void Flush(List<NickSegment> list, StringBuilder sb, string color)
        {
            if (sb.Length == 0) return;
            list.Add(new NickSegment { Text = sb.ToString(), Color = color });
            sb.Length = 0;
        }

        private static bool TryColor(string tag, out string color)
        {
            color = null;
            if (tag.Length == 0) return true;
            if (tag[0] == '#')
            {
                string h = tag.Substring(1);
                int dummy;
                if ((h.Length == 6 || h.Length == 8) && int.TryParse(h.Substring(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out dummy))
                {
                    color = "#" + h.Substring(0, 6).ToLowerInvariant();
                    return true;
                }
                return false;
            }
            return Named.TryGetValue(tag, out color);
        }

        /// <summary>Ник без кодов — именно он уходит в Minecraft.</summary>
        public static string Strip(string raw)
        {
            var sb = new StringBuilder();
            foreach (NickSegment s in Parse(raw)) sb.Append(s.Text);
            return sb.ToString();
        }

        public static bool IsValidPlain(string plain)
        {
            if (plain == null || plain.Length < 3 || plain.Length > MaxVisible) return false;
            foreach (char c in plain)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')) return false;
            return true;
        }
    }
}
