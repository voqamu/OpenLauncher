// MoonLoader: сторонняя программа, которая запускает в игре скрипты .lua. Авторы: FYP, hnnssy, EvgeN 1137, https://www.blast.hk/threads/13305/
//
// В официальном списке файлов игры его нет, поэтому есть три пути:
//   1. перенести из другой папки с игрой вместе со скриптами, библиотеками и настройками;
//   2. скачать набор с сервера проекта, см. ModSet.cs;
//   3. если сервер не отвечает, скачать архив с сайта авторов. Контрольная сумма записана в Core.cs, другой архив не поставится.
// Файлы, которые уже лежат в игре, не заменяются.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace OpenLauncher
{
    public static class MoonLoader
    {
        /// <summary>Папка рядом с лаунчером, где лежит скачанный архив.</summary>
        public const string StoreFolder = "moonloader-archive";
        private const string LuaName = "lua51.dll";
        internal const string AsiName = "MoonLoader.asi", LogName = "moonloader.log";

        public static bool IsInstalled(string game)
        {
            return game != null && File.Exists(Path.Combine(game, AsiName));
        }

        private static readonly object VersionLock = new object();
        private static string versionKey;
        private static int version;

        /// <summary>Версия установленного MoonLoader, для v.026.5 это 26. 0, если узнать не удалось.</summary>
        public static int VersionOf(string game)
        {
            try
            {
                var file = new FileInfo(Path.Combine(game, AsiName));
                if (!file.Exists || file.Length > 50000000) return 0;
                var key = file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
                lock (VersionLock)
                {
                    if (key == versionKey) return version; // читать два мегабайта при каждом открытии окна незачем
                    using (var f = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(f, Encoding.GetEncoding(28591)))
                    {
                        var m = Regex.Match(r.ReadToEnd(), @"MoonLoader v\.(\d{3})");
                        version = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                    }
                    versionKey = key;
                    return version;
                }
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }

        private static string Archive(PluginRelease release, string store) { return Path.Combine(store, Path.GetFileName(release.Url)); }

        public static bool IsDownloaded(PluginRelease release, string store)
        {
            var zip = Archive(release, store);
            return File.Exists(zip) && ModernCore.Sha256(zip).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);
        }

        public static async Task DownloadAsync(PluginRelease release, string store)
        {
            if (IsDownloaded(release, store)) return;
            Directory.CreateDirectory(store);
            string zip = Archive(release, store), part = zip + ".part";
            try
            {
                await Net.DownloadAsync(release.Url, part, release.Size, n => { }).ConfigureAwait(false);
                if (!ModernCore.Sha256(part).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("архив не совпал с контрольной суммой"));
                File.Delete(zip);
                File.Move(part, zip);
            }
            finally { File.Delete(part); }
        }

        /// <summary>Распаковывает скачанный архив в игру.</summary>
        public static void Install(PluginRelease release, string game, string store)
        {
            if (!IsDownloaded(release, store)) throw new IOException(L.T("MoonLoader не скачан"));
            using (var archive = ZipFile.OpenRead(Archive(release, store)))
            {
                // bass.dll из архива не берётся: у игры есть своя, новее.
                var wanted = archive.Entries.Where(e => e.Name.Length > 0 && IsWanted(Name(e))).OrderBy(e => IsAsi(Name(e))).ToList();
                if (!wanted.Any(e => IsAsi(Name(e)))) throw new IOException(L.T("в архиве нет ") + AsiName);
                foreach (var e in wanted) Put(Path.Combine(game, Name(e)), target => e.ExtractToFile(target));
            }
        }

        /// <summary>Копирует MoonLoader из другой игры вместе со скриптами, библиотеками и настройками. Ту игру не меняет.</summary>
        /// <returns>Сколько файлов скопировано.</returns>
        public static int CopyFrom(string source, string game)
        {
            if (!IsInstalled(source)) throw new IOException(L.T("в папке ") + source + L.T(" нет MoonLoader"));
            var root = Path.GetFullPath(source).TrimEnd('\\') + "\\";
            var folder = Path.Combine(root, Mods.FolderName);
            var files = (Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : new string[0]).ToList();
            files.RemoveAll(f => Path.GetFileName(f).Equals(LogName, StringComparison.OrdinalIgnoreCase)); // журнал занят, пока та игра запущена
            if (File.Exists(root + LuaName)) files.Add(root + LuaName);
            files.Add(root + AsiName);
            return files.Count(f => Put(Path.Combine(game, f.Substring(root.Length)), target => File.Copy(f, target)));
        }

        /// <summary>Сам MoonLoader ставится последним: без него остальные файлы ни на что не влияют.</summary>
        private static bool Put(string target, Action<string> write)
        {
            if (File.Exists(target)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            try
            {
                File.Delete(target + ".new");
                write(target + ".new");
                File.Move(target + ".new", target);
            }
            finally { File.Delete(target + ".new"); }
            return true;
        }

        private static string Name(ZipArchiveEntry e) { return e.FullName.Replace('/', '\\'); }

        private static bool IsAsi(string name) { return name.Equals(AsiName, StringComparison.OrdinalIgnoreCase); }

        private static bool IsWanted(string name)
        {
            return IsAsi(name) || name.Equals(LuaName, StringComparison.OrdinalIgnoreCase) ||
                (name.StartsWith(Mods.FolderName + "\\", StringComparison.OrdinalIgnoreCase) && name.Split('\\').All(FileCheck.IsSafeName));
        }
    }
}
