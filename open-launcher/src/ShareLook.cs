// Цвета, худ и графика из файлов .ini для «Поделиться сборкой». Сам файл настроек другу не уходит никогда:
// из него выбираются отдельные строки, а остальное остаётся дома.
//   - Строка подходит, если в названии ключа, раздела или файла есть цвет, худ или радар, а значение это число, цвет или «да/нет».
//   - Ключи, похожие на пароль, пин-код, ник, счёт или телефон, не берутся, даже если значение подходит.
//   - У ReShade и его пресетов берутся и другие строки, но без путей на диске и папки со скриншотами.
//   - Пояснения не берутся: в них можно написать что угодно.
// Файлы .json не разбираются: скрипт, которому вернули только часть такого файла, обычно ломается.
// Чужой файл при установке проходит через то же самое.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenLauncher
{
    public static class ShareLook
    {
        internal const int MostBytes = 1000000;

        private static readonly Regex Look = new Regex(/*ru*/@"colou?r|clr|cvet|цвет|rgb|hue|tint|palette|theme|alpha|opacity|gamma|bright|contrast|satur|hud|radar|худ|радар|skygfx|timecyc", RegexOptions.IgnoreCase);
        private static readonly Regex Private = new Regex(/*ru*/@"pass|parol|пароль|pin(?![kg])|пин|code|kod|код|token|secret|login|логин|nick|ник|name|имя|acc|акк|mail|phone|телефон|card|карт|bank|банк|number|номер|telegram|discord|key|auth", RegexOptions.IgnoreCase);
        private const string One = @"(?:true|false|on|off|yes|no|[-+]?(?:\d{1,10}(?:\.\d{1,10})?|\.\d{1,10})(?:e[-+]?\d{1,3})?|0x[0-9a-f]{1,8}|#[0-9a-f]{3,8}|\{[0-9a-f]{6}\}|[0-9a-f]{6}|[0-9a-f]{8})";
        private static readonly Regex Simple = new Regex(@"\A(""?)" + One + @"(?:\s*[,;| ]\s*" + One + @")*\1\z", RegexOptions.IgnoreCase);
        private static readonly Regex DiskPath = new Regex(@"[A-Za-z]:[\\/]|\\\\|%\w+%|(?:^|[\\/])\.\.\.*[\\/]\.\.");

        /// <summary>Настройки графических плагинов: в них одни числа о картинке.</summary>
        private static readonly string[] Graphic = { "realskybox.sa.ini", "silentpatchsa.ini", "skygfx.ini" };

        public static bool IsSettings(string target) { return Path.GetExtension(target).Equals(".ini", StringComparison.OrdinalIgnoreCase); }
        public static bool IsGraphic(string target) { return Graphic.Contains(target.ToLowerInvariant()); }

        /// <summary>То из файла, чем можно поделиться. Пусто, если ничего.</summary>
        /// <param name="names">Ники игрока.</param>
        /// <param name="game">Папка игры: путь внутри неё станет коротким. Для чужого файла null.</param>
        public static byte[] Clean(string target, byte[] bytes, IEnumerable<string> names, string game)
        {
            var none = new byte[0];
            // Пределы движка игры: слово «радар» там есть, но половина такого файла может сломать игру.
            if (bytes.Length > MostBytes || Path.GetFileName(target).StartsWith("fastman92", StringComparison.OrdinalIgnoreCase)) return none;
            string text;
            Encoding encoding = new UTF8Encoding(false, true);
            try { text = encoding.GetString(bytes); }
            catch (DecoderFallbackException) { encoding = Encoding.GetEncoding(1251); text = encoding.GetString(bytes); } // скрипты для SA-MP часто пишут так
            var lines = Lines(target, text.TrimStart('\uFEFF'), names.Where(n => n != null && n.Length > 2).ToList(), game);
            return lines.Count == 0 ? none : encoding.GetBytes(string.Join("\r\n", lines) + "\r\n");
        }

        /// <summary>Сколько настроек в готовом файле, без строк с названиями разделов.</summary>
        public static int Count(byte[] clean) { return Encoding.GetEncoding(28591).GetString(clean).Split('\n').Count(l => l.Contains("=")); }

        private static List<string> Lines(string target, string text, List<string> names, string game)
        {
            var file = Path.GetFileNameWithoutExtension(target);
            var atRoot = target.IndexOf('\\') < 0;
            var reShade = atRoot && (file.StartsWith("ReShade", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(text, @"^Techniques=", RegexOptions.Multiline));
            var all = IsGraphic(target);
            var lookFile = Look.IsMatch(file) && !Private.IsMatch(file);
            var result = new List<string>();
            string section = "", written = null;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line.Length > 20000) continue;
                if (line[0] == '[' && line.EndsWith("]")) { section = line; continue; }
                var at = line.IndexOf('=');
                if (at <= 0) continue;
                string key = line.Substring(0, at).Trim(), value = line.Substring(at + 1).Trim();
                if (reShade)
                {
                    if (Regex.IsMatch(section, @"\A\[(SCREENSHOT|SCREENSHOTS|APP|ADDON|INPUT)\]\z", RegexOptions.IgnoreCase)) continue;
                    if (!string.IsNullOrEmpty(game)) value = Regex.Replace(value, Regex.Escape(game.TrimEnd('\\') + "\\"), ".\\", RegexOptions.IgnoreCase);
                    if (DiskPath.IsMatch(value)) continue;
                }
                else
                {
                    value = Regex.Replace(value, @"\s+(;|//).*\z", ""); // пояснение в конце строки
                    if (!Simple.IsMatch(value) || Private.IsMatch(key) || Private.IsMatch(section)) continue;
                    if (!all && !lookFile && !Look.IsMatch(key) && !Look.IsMatch(section)) continue;
                }
                if (Personal(section + "\n" + key + "\n" + value, names)) continue;
                if (section != written && section.Length > 0) result.Add(section);
                written = section;
                result.Add(key + "=" + value);
            }
            return result;
        }

        private static bool Personal(string text, List<string> names)
        {
            return names.Concat(new[] { Environment.UserName, Environment.MachineName }).Any(n => n.Length > 2 && text.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
