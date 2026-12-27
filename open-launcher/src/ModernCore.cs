// БЕТА, по умолчанию выключено. ModernCore: сторонний плагин, который переводит игру на DirectX 11.
//   ModernCore by Softik Inquisitor, https://github.com/xKumorio/ModernCore, лицензия CC BY-NC-SA 4.0.
//
// Кода плагина здесь нет. Лаунчер скачивает официальный релиз, сверяет контрольную сумму из Core.cs
// и кладёт файл .asi рядом с игрой. Включён плагин или нет, видно по самому файлу, отдельной настройки нет.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace OpenLauncher
{
    public static class ModernCore
    {
        /// <summary>Папка рядом с лаунчером, где лежит скачанный плагин.</summary>
        public const string StoreFolder = "moderncore";
        private const string IniName = "ModernCore.ini", Section = "[ModernCore]";

        /// <summary>Копии плагина в папке игры, в том числе поставленные игроком вручную.</summary>
        public static List<string> Installed(string game)
        {
            return Directory.GetFiles(game)
                .Where(f => Path.GetExtension(f).Equals(".asi", StringComparison.OrdinalIgnoreCase) &&
                            Path.GetFileName(f).IndexOf("ModernCore", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
        }

        public static bool IsDownloaded(PluginRelease release, string store)
        {
            return Matches(Path.Combine(store, release.FileName), release.FileSha256);
        }

        /// <summary>Скачивает архив и достаёт из него плагин. Игру не трогает.</summary>
        public static async Task DownloadAsync(PluginRelease release, string store)
        {
            Directory.CreateDirectory(store);
            string zip = Path.Combine(store, "download.part"), part = Path.Combine(store, "plugin.part");
            try
            {
                await Net.DownloadAsync(release.Url, zip, release.Size, n => { }).ConfigureAwait(false);
                if (!Matches(zip, release.Sha256)) throw new IOException(L.T("архив не совпал с контрольной суммой"));
                using (var archive = ZipFile.OpenRead(zip))
                {
                    var entry = archive.GetEntry(release.FileName);
                    if (entry == null) throw new IOException(L.T("в архиве нет файла плагина"));
                    entry.ExtractToFile(part, true);
                }
                if (!Matches(part, release.FileSha256)) throw new IOException(L.T("плагин не совпал с контрольной суммой"));
                var ready = Path.Combine(store, release.FileName);
                File.Delete(ready);
                File.Move(part, ready);
            }
            finally
            {
                File.Delete(zip);
                File.Delete(part);
            }
        }

        /// <summary>Ставит скачанный плагин в игру. Отправка данных отключается раньше, чем он там появится.</summary>
        public static void Enable(PluginRelease release, string game, string store)
        {
            TurnOffReports(game);
            if (Installed(game).Count > 0) return; // двух копий быть не должно
            if (!IsDownloaded(release, store)) throw new IOException(L.T("плагин не скачан"));
            var target = Path.Combine(game, release.FileName);
            try
            {
                File.Copy(Path.Combine(store, release.FileName), target + ".new", true);
                File.Move(target + ".new", target);
            }
            finally { File.Delete(target + ".new"); }
        }

        /// <summary>Убирает плагин из игры. Если это другая сборка, например поставленная вручную, её копия остаётся в папке лаунчера.</summary>
        public static void Disable(PluginRelease release, string game, string store)
        {
            foreach (var file in Installed(game))
            {
                var hash = Sha256(file);
                if (!hash.Equals(release.FileSha256, StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(store);
                    var copy = Path.Combine(store, Path.GetFileNameWithoutExtension(file) + "_my_" + hash.Substring(0, 8) + ".asi");
                    if (!Matches(copy, hash)) File.Copy(file, copy, true);
                }
                File.Delete(file);
            }
        }

        /// <summary>
        /// Ставит Telemetry=0 в ModernCore.ini. Без этой строки плагин сам отправляет автору
        /// данные о компьютере, FPS и журналы. Остальные настройки остаются как есть.
        /// </summary>
        public static void TurnOffReports(string game)
        {
            var path = Path.Combine(game, IniName);
            // Latin-1 переводит каждый байт в один символ и обратно, поэтому текст в любой кодировке не испортится.
            var latin = Encoding.GetEncoding(28591);
            var old = File.Exists(path) ? latin.GetString(File.ReadAllBytes(path)) : "";
            var text = WithoutReports(old);
            if (text == old) return;
            File.WriteAllBytes(path + ".tmp", latin.GetBytes(text));
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null); else File.Move(path + ".tmp", path);
        }

        internal static string WithoutReports(string ini)
        {
            const string off = "Telemetry=0";
            var lines = ini.Split('\n').ToList();
            var section = lines.FindIndex(l => l.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
            if (section < 0) return ini + (ini.Length == 0 || ini.EndsWith("\n") ? "" : "\r\n") + Section + "\r\n" + off + "\r\n";

            var found = false;
            for (var i = section + 1; i < lines.Count && !lines[i].TrimStart().StartsWith("["); i++)
            {
                if (!Regex.IsMatch(lines[i], @"^\s*Telemetry\s*=", RegexOptions.IgnoreCase)) continue;
                found = true;
                if (!Regex.IsMatch(lines[i], @"^\s*Telemetry\s*=\s*0\s*$", RegexOptions.IgnoreCase)) lines[i] = off + "\r";
            }
            if (!found)
            {
                if (!lines[section].EndsWith("\r")) lines[section] += "\r";
                lines.Insert(section + 1, off + "\r");
                if (section + 2 == lines.Count) lines.Add("");
            }
            return string.Join("\n", lines);
        }

        private static bool Matches(string path, string sha256)
        {
            return File.Exists(path) && Sha256(path).Equals(sha256, StringComparison.OrdinalIgnoreCase);
        }

        internal static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }
    }
}
