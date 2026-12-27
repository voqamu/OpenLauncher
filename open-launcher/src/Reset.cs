// «Сбросить игру»: возвращает чистую игру из официального списка.
//   1. Находит в папке игры всё, чего нет в списке: MoonLoader, скрипты, моды, чужие плагины. Ничего не меняет.
//   2. Игрок видит полный перечень и соглашается. Файлы, которых в нём не было, не затрагиваются.
//   3. Лишнее переносится в папку replaced рядом с лаунчером, а изменённые файлы игры заменяются официальными.
//      При ошибке всё возвращается на место.
//
// Не корзина, а папка: на флешке корзины нет, и Windows удалила бы файлы сразу насовсем.
// Журналы, чат-логи и скриншоты остаются на месте, настройки сбрасываются только по отдельной галочке.
// За пределы папки игры сброс не выходит: ссылки на другие папки он пропускает.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenLauncher
{
    public enum ExtraKind { Mod, Plugin, Other, Setting, Own }

    /// <summary>Файл в папке игры, которого нет в официальном списке.</summary>
    public sealed class ExtraFile
    {
        public string Target; // от папки игры: moonloader\my.lua
        public ExtraKind Kind;
        public long Size;
    }

    public sealed class ResetPlan
    {
        public string Game;
        /// <summary>Официальные файлы, которых нет или которые отличаются.</summary>
        public UpdatePlan Update;
        public List<ExtraFile> Extras = new List<ExtraFile>();
        /// <summary>Папки и файлы, которые на самом деле лежат в другом месте. Они не затрагиваются.</summary>
        public List<string> Links = new List<string>();

        public List<ExtraFile> Of(ExtraKind kind) { return Extras.Where(e => e.Kind == kind).ToList(); }

        /// <summary>Что уйдёт в резервную папку.</summary>
        public List<ExtraFile> Remove(bool settings)
        {
            return Extras.Where(e => e.Kind != ExtraKind.Own && (settings || e.Kind != ExtraKind.Setting)).ToList();
        }

        /// <summary>Настройки из официального списка, которые отличаются от официальных.</summary>
        public List<GameFile> ChangedSettings { get { return Update.KeptFiles.Concat(Update.Editable).ToList(); } }

        public int SettingsCount { get { return Of(ExtraKind.Setting).Count + ChangedSettings.Count; } }

        /// <summary>Что скачать и поставить.</summary>
        public UpdatePlan Files(bool settings)
        {
            var all = new UpdatePlan { Checked = Update.Checked };
            all.Download.AddRange(Update.Download);
            all.Own.AddRange(Update.Own);
            if (!settings) return all;
            all.Download.AddRange(ChangedSettings);
            all.Own.AddRange(ChangedSettings);
            return all;
        }

        /// <summary>Игра и так чистая.</summary>
        public bool Empty { get { return Remove(true).Count == 0 && Files(true).Download.Count == 0; } }
    }

    public static class GameReset
    {
        // Здесь лежат только моды, поэтому и настройки в этих папках уходят вместе с ними.
        private static readonly string[] ModFolders = { Mods.FolderName, "modloader", "cleo", "mods", Preload.FolderName };
        private static readonly string[] ModFiles = { "MoonLoader.asi", "lua51.dll" };
        private static readonly string[] Programs = { ".asi", ".dll", ".exe", ".sf", ".cleo", ".cs", ".lua", ".luac" };
        private static readonly string[] Pictures = { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".mp4", ".avi", ".mkv" };
        private static readonly string[] OwnNames = { "screen", /*ru*/"скрин", "chatlog", "chat_log", "chat-log", /*ru*/"чатлог", /*ru*/"чат-лог", "gta san andreas user files" };

        // ---------- Что нашлось ----------

        /// <summary>Почему эту папку сбрасывать нельзя. null, если можно.</summary>
        /// <param name="files">Официальный список.</param>
        public static string WhyNot(string game, List<GameFile> files)
        {
            var root = Full(game);
            if (root.Equals(Path.GetPathRoot(root), StringComparison.OrdinalIgnoreCase)) return L.T("игра лежит прямо в корне диска, рядом могут быть чужие файлы");
            if (IsLink(root)) return L.T("папка с игрой это ссылка на другую папку. Укажите настоящую кнопкой «Выбрать»");
            // Если gta_sa.exe лежит, например, на рабочем столе, лишним оказалось бы всё, что лежит рядом.
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var common = new[] { Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.Windows,
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(Environment.GetFolderPath).Concat(new[] { home, home.Length == 0 ? "" : Path.Combine(home, "Downloads") });
            if (common.Any(c => c.Length > 0 && (Full(c) + "\\").StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))) return L.T("игра лежит в общей папке, рядом могут быть чужие файлы");
            if (!files.Any(f => f.Target.Equals(Launch.GameExe, StringComparison.OrdinalIgnoreCase))) return L.T("в официальном списке нет ") + Launch.GameExe;
            if (files.Count(f => File.Exists(Path.Combine(root, f.Target))) * 2 < files.Count) return L.T("в папке нет большей части файлов игры. Сначала нажмите «Починить игру»");
            return null;
        }

        /// <summary>Находит лишние файлы. Ничего не меняет.</summary>
        /// <param name="official">Все имена из официального списка, см. GameUpdate.Names.</param>
        /// <param name="program">Файл самого лаунчера: он может лежать прямо в папке игры.</param>
        public static void Scan(ResetPlan plan, HashSet<string> official, string launcher, string program)
        {
            Walk(plan, official, Full(plan.Game), "", Full(launcher), program);
            plan.Extras = plan.Extras.OrderBy(e => e.Kind).ThenBy(e => e.Target, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void Walk(ResetPlan plan, HashSet<string> official, string folder, string relative, string launcher, string program)
        {
            var beside = folder.Equals(launcher, StringComparison.OrdinalIgnoreCase);
            foreach (var path in Directory.GetFiles(folder))
            {
                var name = Path.GetFileName(path);
                var target = Path.Combine(relative, name);
                if (official.Contains(target) || (beside && IsLauncherFile(path, program))) continue;
                if (IsLink(path)) { plan.Links.Add(target); continue; }
                plan.Extras.Add(new ExtraFile { Target = target, Kind = KindOf(target), Size = new FileInfo(path).Length });
            }
            foreach (var path in Directory.GetDirectories(folder))
            {
                var name = Path.GetFileName(path);
                if (IsLink(path)) { plan.Links.Add(Path.Combine(relative, name)); continue; }
                if (path.Equals(launcher, StringComparison.OrdinalIgnoreCase) || (beside && LauncherFolders.Contains(name, StringComparer.OrdinalIgnoreCase))) continue;
                if (Launch.HasGame(path)) continue; // другая игра
                Walk(plan, official, path, Path.Combine(relative, name), launcher, program);
            }
        }

        private static readonly string[] LauncherFolders = { Portable.GameFolderName, Portable.ProfileFolder, GameUpdate.StageFolder, GameUpdate.BackupFolder,
            Graphics.StoreFolder, ModernCore.StoreFolder, MoonLoader.StoreFolder, OldCasing.StoreFolder, Builds.FolderName };

        private static bool IsLauncherFile(string path, string program)
        {
            var name = Path.GetFileName(path).ToLowerInvariant();
            return path.Equals(program, StringComparison.OrdinalIgnoreCase) || name.StartsWith("openlauncher") || name.StartsWith("settings.json") || name == "files.lock" || name == LauncherLog.FileName || name.StartsWith(GameRun.FileName) || name.StartsWith(NoScripts.FileName) || name.StartsWith(ScriptSets.FileName) || name.StartsWith(Builds.FileName) || name.StartsWith(Swap.JournalName) ||
                (new[] { "servers-", "files-", "installed-" }.Any(name.StartsWith) && name.Contains(".json"));
        }

        internal static ExtraKind KindOf(string target)
        {
            var parts = target.ToLowerInvariant().Split('\\');
            var name = parts.Last();
            var type = Path.GetExtension(name.EndsWith(Mods.Disabled) ? name.Substring(0, name.Length - Mods.Disabled.Length) : name);
            var program = Programs.Contains(type);
            if (!program && parts.Any(p => OwnNames.Any(p.Contains))) return ExtraKind.Own;
            if ((parts.Length > 1 && ModFolders.Contains(parts[0], StringComparer.OrdinalIgnoreCase)) || ModFiles.Contains(name, StringComparer.OrdinalIgnoreCase)) return ExtraKind.Mod;
            if (program) return ExtraKind.Plugin;
            if (type == ".log" || type == ".dmp" || Pictures.Contains(type) || (type == ".txt" && (name.Contains("log") || name.StartsWith("!"))) || (parts.Length > 1 && (parts[0] == "logs" || parts[0] == "crashlog"))) return ExtraKind.Own;
            return FileCheck.IsUserFile(name) ? ExtraKind.Setting : ExtraKind.Other;
        }

        // ---------- Сброс ----------

        /// <summary>
        /// Переносит лишнее в резервную папку и ставит скачанные официальные файлы.
        /// Если что-то не вышло, возвращает всё на место.
        /// </summary>
        /// <param name="backup">Новая папка. Пути внутри неё такие же, как в игре.</param>
        public static void Run(ResetPlan plan, bool settings, string stage, string backup, Dictionary<string, string> installed)
        {
            var game = Full(plan.Game);
            var files = plan.Files(settings);
            var remove = plan.Remove(settings);
            var bad = files.Unique.FirstOrDefault(f => !GameUpdate.IsStaged(stage, f));
            if (bad != null) throw new IOException(L.T("не скачан файл ") + bad.Target);
            CheckLinks(game, remove.Select(e => e.Target).Concat(files.Download.Select(f => f.Target)));
            if (Directory.Exists(backup)) throw new IOException(L.T("папка ") + backup + L.T(" уже есть"));
            if (remove.Any(e => Path.Combine(backup, e.Target).Length >= 260)) throw new IOException(L.T("путь к лаунчеру слишком длинный для резервной копии, перенесите его ближе к корню диска"));

            var moved = new List<ExtraFile>();
            try
            {
                foreach (var e in remove)
                {
                    string from = Path.Combine(game, e.Target), to = Path.Combine(backup, e.Target);
                    if (!File.Exists(from)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.SetAttributes(from, FileAttributes.Normal);
                    File.Move(from, to);
                    moved.Add(e);
                }
                if (files.Download.Count > 0) GameUpdate.Install(files, game, stage, backup, installed);
            }
            catch (Exception e)
            {
                if (!PutBack(moved, game, backup)) throw new IOException(e.Message.TrimEnd('.') + L.T(". Часть файлов вернуть не удалось, они лежат в папке ") + backup, e);
                throw;
            }
            foreach (var folder in moved.Select(e => Path.GetDirectoryName(e.Target)).Distinct(StringComparer.OrdinalIgnoreCase)) RemoveEmpty(game, folder);
        }

        private static bool PutBack(List<ExtraFile> moved, string game, string backup)
        {
            var all = true;
            foreach (var e in moved)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(game, e.Target)));
                    File.Move(Path.Combine(backup, e.Target), Path.Combine(game, e.Target));
                }
                catch (IOException) { all = false; }
                catch (UnauthorizedAccessException) { all = false; }
            if (all) foreach (var folder in moved.Select(e => Path.GetDirectoryName(e.Target)).Distinct(StringComparer.OrdinalIgnoreCase)) RemoveEmpty(Path.GetDirectoryName(backup), Path.Combine(Path.GetFileName(backup), folder));
            return all;
        }

        /// <summary>Убирает папку и те, в которых она лежит, если они опустели. Папку с файлами Windows так не удалит.</summary>
        internal static void RemoveEmpty(string root, string folder)
        {
            try
            {
                for (; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
                {
                    var path = Path.Combine(root, folder);
                    if (!Directory.Exists(path)) continue;
                    if (Directory.EnumerateFileSystemEntries(path).Any()) return;
                    Directory.Delete(path);
                }
            }
            catch (IOException) { } // пустая папка ничему не мешает
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Не даёт менять файлы, которые через ссылку на самом деле лежат в другом месте.</summary>
        internal static void CheckLinks(string game, IEnumerable<string> targets)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in targets)
                for (var folder = Path.GetDirectoryName(target); !string.IsNullOrEmpty(folder) && seen.Add(folder); folder = Path.GetDirectoryName(folder))
                {
                    var path = Path.Combine(game, folder);
                    if (Directory.Exists(path) && IsLink(path)) throw new IOException(L.T("папка ") + folder + L.T(" в игре это ссылка в другое место, такие файлы лаунчер не меняет"));
                }
        }

        private static bool IsLink(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }

        private static string Full(string path)
        {
            var full = Path.GetFullPath(path);
            return full.Length > Path.GetPathRoot(full).Length ? full.TrimEnd('\\') : full;
        }
    }
}
