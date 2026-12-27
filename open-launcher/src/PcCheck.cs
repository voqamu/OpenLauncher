// Проверка компьютера: что может помешать игре запуститься. Только смотрит и объясняет.
// Лаунчер ничего не устанавливает, антивирус не выключает и исключений в него не добавляет.
//
// Что читается, и только на этом компьютере:
//   - свободное место на дисках;
//   - какие библиотеки нужны gta_sa.exe и плагинам. Это написано в самих файлах, и так же их ищет Windows;
//   - каких программ и библиотек игры не хватает по официальному списку: их часто убирает антивирус;
//   - название антивируса и журнал Защитника Windows, но только записи о файлах игры и лаунчера.
// Проверка идёт в фоне и запуску не мешает.
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenLauncher
{
    /// <summary>Good: всё в порядке. Note: стоит знать. Bad: из-за этого игра может не запуститься.</summary>
    public enum PcLevel { Good, Note, Bad }

    public sealed class PcFinding
    {
        public PcLevel Level { get; set; }
        public string Title { get; set; }
        /// <summary>Что делать, простыми словами. Может быть пустым.</summary>
        public string Text { get; set; }
        /// <summary>Официальная страница или пусто.</summary>
        public string Link { get; set; }
        public bool Bad { get { return Level == PcLevel.Bad; } }
        public string Mark { get { return Level == PcLevel.Good ? "✓" : Level == PcLevel.Bad ? "!" : "·"; } }
    }

    /// <summary>Запись Защитника Windows о файле.</summary>
    public sealed class GuardRecord
    {
        public string Path;
        /// <summary>Не удалил файл, а не дал программе записать в защищённую папку.</summary>
        public bool Folder;
    }

    /// <summary>Всё, что проверка узнаёт о компьютере. Тесты подставляют своё.</summary>
    public sealed class PcFacts
    {
        /// <summary>Папка игры или null, если игры ещё нет.</summary>
        public string Game;
        public string Launcher;
        /// <summary>Официальный список или null, если он ещё не скачан.</summary>
        public List<GameFile> Files;
        /// <summary>Свободно байт на диске этой папки или -1, если узнать не удалось.</summary>
        public Func<string, long> Free = PcCheck.FreeSpace;
        /// <summary>Есть ли такая библиотека в Windows.</summary>
        public Func<string, bool> InWindows = PcCheck.InWindows;
        public string WindowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public List<GuardRecord> Guard = new List<GuardRecord>();
        public List<string> Antiviruses = new List<string>();
    }

    public static class PcCheck
    {
        public const string DirectXPage = "https://www.microsoft.com/download/details.aspx?id=8109";
        private const string MediaPack = "Media Feature Pack", MediaPage = "https://support.microsoft.com/windows/media-feature-pack-for-windows-n-8622b390-4ce6-43c9-9b42-549e5328e407";
        private const string RuntimePage = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist";
        private const long LowSpace = 1000000000, LowWindows = 2000000000, WholeGame = 12000000000;

        // ---------- Проверка ----------

        public static PcFacts Collect(string game, string launcher, Project project)
        {
            var facts = new PcFacts { Game = game, Launcher = launcher };
            try
            {
                var list = FileList.SavedPath(launcher, project);
                if (File.Exists(list)) facts.Files = GameUpdate.Parse(File.ReadAllText(list, Encoding.UTF8), Graphics.Old);
            }
            catch (Exception) { } // список испорчен, обойдёмся без него
            facts.Guard = ReadGuard(new[] { game, launcher }.Where(f => f != null).ToList());
            facts.Antiviruses = ReadAntiviruses();
            return facts;
        }

        public static List<PcFinding> Run(PcFacts facts)
        {
            var found = new List<PcFinding>();
            Space(facts, found);
            if (facts.Game != null) Components(facts, found);
            Guards(facts, found);
            return found.OrderByDescending(f => f.Level).ToList();
        }

        /// <summary>Отпечаток плохого: скрытое сообщение вернётся, только если появится что-то новое.</summary>
        public static string Signature(List<PcFinding> found) { return FileCheck.Fingerprint(found.Where(f => f.Bad).Select(f => f.Title)); }

        private static void Add(List<PcFinding> found, PcLevel level, string title, string text = "", string link = "")
        {
            found.Add(new PcFinding { Level = level, Title = title, Text = text, Link = link });
        }

        // ---------- Игра не запустилась ----------

        /// <summary>Объясняет отказ Windows запустить игру. null, если причина в другом.</summary>
        public static string StartProblem(Exception e)
        {
            var windows = e.GetBaseException() as System.ComponentModel.Win32Exception;
            if (windows == null) return null;
            switch (windows.NativeErrorCode)
            {
                case 225: case 226: return L.T("антивирус считает игру опасной и не даёт её запустить. Посмотрите его журнал");
                case 1260: return L.T("запуск запрещён настройками Windows или антивирусом");
                case 193: case 216: return L.T("файл {0} повреждён. Нажмите «Починить» в разделе «Файлы игры»", Launch.GameExe);
                default: return null;
            }
        }

        /// <summary>С такими кодами игра закрывается, если Windows не смогла загрузить нужную библиотеку.</summary>
        public static bool IsLibraryCode(string code) { return code == "c0000135" || code == "c000007b" || code == "c0000139" || code == "c0000138"; }

        // ---------- Место ----------

        internal static long FreeSpace(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }
            catch (ArgumentException) { return -1; } // сетевая папка
            catch (IOException) { return -1; }
            catch (UnauthorizedAccessException) { return -1; }
        }

        private static string Drive(string path) { return Path.GetPathRoot(Path.GetFullPath(path)).TrimEnd('\\'); }

        private static void Space(PcFacts facts, List<PcFinding> found)
        {
            var before = found.Count;
            if (facts.Game == null)
            {
                var need = facts.Files == null || facts.Files.Count == 0 ? WholeGame : facts.Files.Sum(f => f.Size);
                var free = facts.Free(facts.Launcher);
                if (free >= 0 && free < need + LowSpace)
                    Add(found, PcLevel.Bad, L.T("Не хватит места, чтобы скачать игру: на диске {0} свободно {1}, нужно {2}", Drive(facts.Launcher), Share.SizeText(free), Share.SizeText(need + LowSpace)),
                        L.T("Освободите место или перенесите папку лаунчера на другой диск."));
            }
            var limits = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            limits[Drive(facts.WindowsFolder)] = LowWindows; // здесь временные файлы и файл подкачки
            foreach (var folder in new[] { facts.Game, facts.Launcher }.Where(f => f != null)) if (!limits.ContainsKey(Drive(folder))) limits[Drive(folder)] = LowSpace;
            foreach (var limit in limits)
            {
                var free = facts.Free(limit.Key + "\\");
                if (free >= 0 && free < limit.Value && found.Count == before)
                    Add(found, PcLevel.Bad, L.T("Мало места на диске {0}: свободно {1}", limit.Key, Share.SizeText(free)), L.T("Игра пишет на диск во время работы и без места может не запуститься или вылететь. Освободите хотя бы {0}.", Share.SizeText(limit.Value)));
            }
            if (found.Count == before) Add(found, PcLevel.Good, L.T("Места на диске хватает"));
        }

        // ---------- Компоненты Windows ----------

        private static readonly string Windows32 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);

        /// <summary>Игра 32-битная, поэтому и библиотеки нужны 32-битные.</summary>
        internal static bool InWindows(string name)
        {
            if (File.Exists(Path.Combine(Windows32, name))) return true;
            // Старые библиотеки Visual C++ лежат не в System32, а в папке WinSxS.
            var old = Regex.Match(name, @"\A(?:msvc[rpm]|mfc)(80|90)u?\.dll\z", RegexOptions.IgnoreCase);
            if (!old.Success) return false;
            try { return Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "WinSxS"), "x86_microsoft.vc" + old.Groups[1].Value + "*").Length > 0; }
            catch (IOException) { return true; } // узнать не удалось: лучше промолчать
            catch (UnauthorizedAccessException) { return true; }
        }

        private static void Components(PcFacts facts, List<PcFinding> found)
        {
            var before = found.Count;
            var missing = Missing(facts.Game, new[] { Launch.GameExe }, facts.InWindows);
            Explain(found, PcLevel.Bad, missing, null);

            // Плагин, которому чего-то не хватает, просто не загрузится, а игра запустится.
            List<string> plugins;
            try { plugins = Directory.GetFiles(facts.Game, "*.asi").Select(Path.GetFileName).ToList(); }
            catch (IOException) { plugins = new List<string>(); }
            catch (UnauthorizedAccessException) { plugins = new List<string>(); }
            foreach (var p in plugins)
            {
                var own = Missing(facts.Game, new[] { p }, facts.InWindows).Except(missing, StringComparer.OrdinalIgnoreCase).ToList();
                Explain(found, PcLevel.Note, own, p);
            }
            if (found.Count == before) Add(found, PcLevel.Good, L.T("Нужные компоненты Windows установлены"));
        }

        private static void Explain(List<PcFinding> found, PcLevel level, List<string> missing, string plugin)
        {
            foreach (var group in missing.GroupBy(ComponentOf))
            {
                var names = string.Join(", ", group);
                var title = group.Key == null ? L.T("Не хватает файла {0}", names) : L.T("Не хватает компонента Windows: {0}", group.Key);
                var text = (plugin == null ? L.T("Без него игра не запустится.") : L.T("Без него не загрузится плагин {0}.", plugin)) + " " +
                    (group.Key == MediaPack ? L.T("Его нет в версиях Windows с буквой N. Он ставится в параметрах Windows, в дополнительных компонентах.") : group.Key == null ? L.T("Его нет ни в папке игры, ни в Windows. Нажмите «Починить» в разделе «Файлы игры».") : L.T("Нужны файлы: {0}. Скачайте компонент со страницы Microsoft, версию x86, даже если Windows 64-битная.", names));
                Add(found, level, title, text, group.Key == null ? "" : group.Key == MediaPack ? MediaPage : group.Key.StartsWith("DirectX") ? DirectXPage : RuntimePage);
            }
        }

        /// <summary>В какой компонент входит библиотека. null, если неизвестно.</summary>
        internal static string ComponentOf(string dll)
        {
            var name = dll.ToLowerInvariant();
            if (Regex.IsMatch(name, @"\A(d3dx(9|10|11)_\d+|d3dcompiler_(3\d|4[0-3])|xinput1_[123]|xaudio2_[0-7]|x3daudio1_\d|xactengine\d_\d+|d3dcsx_\d+)\.dll\z")) return "DirectX (June 2010)";
            if (Regex.IsMatch(name, @"\A(vcruntime140(_1)?|msvcp140(_\w+)?|concrt140|vcomp140|mfc140u?)\.dll\z")) return "Visual C++ 2015-2022";
            if (Regex.IsMatch(name, @"\A(mf|mfplat|mfreadwrite|mfcore|mfplay|evr|wmvcore|wmasf)\.dll\z")) return MediaPack;
            var m = Regex.Match(name, @"\A(?:msvc[rpm]|mfc|vcomp)(80|90|100|110|120)u?\.dll\z");
            if (!m.Success) return null;
            var years = new Dictionary<string, string> { { "80", "2005" }, { "90", "2008" }, { "100", "2010" }, { "110", "2012" }, { "120", "2013" } };
            return "Visual C++ " + years[m.Groups[1].Value];
        }

        /// <summary>Каких библиотек не найдёт Windows, если загрузить эти файлы. Библиотеки из папки игры проверяются тоже.</summary>
        internal static List<string> Missing(string game, IEnumerable<string> files, Func<string, bool> inWindows)
        {
            var missing = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>(files);
            while (queue.Count > 0)
            {
                var file = queue.Dequeue();
                if (!seen.Add(file)) continue;
                foreach (var dll in Imports(Path.Combine(game, file)))
                {
                    if (seen.Contains(dll) || missing.Contains(dll, StringComparer.OrdinalIgnoreCase)) continue;
                    if (File.Exists(Path.Combine(game, dll))) queue.Enqueue(dll);
                    else if (!Regex.IsMatch(dll, @"\A(api|ext)-ms-", RegexOptions.IgnoreCase) && !inWindows(dll)) missing.Add(dll); // api-ms-win-* это не файлы, их подставляет сама Windows
                }
            }
            return missing;
        }

        /// <summary>Имена библиотек, без которых Windows не загрузит программу. Пусто, если файл не читается или устроен необычно.</summary>
        internal static List<string> Imports(string path)
        {
            var names = new List<string>();
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new BinaryReader(f))
                {
                    if (f.Length < 0x40 || r.ReadUInt16() != 0x5A4D) return names;
                    f.Position = 0x3C;
                    long pe = r.ReadUInt32();
                    f.Position = pe;
                    if (r.ReadUInt32() != 0x4550 || r.ReadUInt16() != 0x14C) return names; // только 32-битные
                    int sections = r.ReadUInt16();
                    f.Position = pe + 20;
                    int optional = r.ReadUInt16();
                    f.Position = pe + 24 + 104; // запись об импорте
                    var table = r.ReadUInt32();
                    if (table == 0 || sections > 96) return names;
                    var places = new List<uint[]>();
                    f.Position = pe + 24 + optional;
                    for (var i = 0; i < sections; i++)
                    {
                        r.ReadBytes(8);
                        uint size = r.ReadUInt32(), start = r.ReadUInt32(), raw = r.ReadUInt32(), offset = r.ReadUInt32();
                        r.ReadBytes(16);
                        places.Add(new[] { start, Math.Max(size, raw), offset });
                    }
                    Func<uint, long> at = rva => { var p = places.FirstOrDefault(x => rva >= x[0] && rva - x[0] < x[1]); return p == null ? -1 : (long)rva - p[0] + p[2]; };
                    var from = at(table);
                    for (var i = 0; from >= 0 && i < 500; i++)
                    {
                        f.Position = from + i * 20 + 12;
                        var name = r.ReadUInt32();
                        if (name == 0) break;
                        var place = at(name);
                        if (place < 0) break;
                        f.Position = place;
                        var text = new StringBuilder();
                        for (int c; text.Length < 260 && (c = f.ReadByte()) > 0; ) text.Append((char)c);
                        var dll = text.ToString();
                        if (Regex.IsMatch(dll, @"\A[\w .()@$+-]+\.\w{1,4}\z")) names.Add(dll);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return names;
        }

        // ---------- Антивирус ----------

        private static void Guards(PcFacts facts, List<PcFinding> found)
        {
            var before = found.Count;
            var name = facts.Antiviruses.Count == 0 ? "" : string.Join(", ", facts.Antiviruses);
            // Запись остаётся в журнале и после того, как файл вернули. Важно, чего не хватает сейчас.
            var taken = facts.Guard.Where(g => !g.Folder && !File.Exists(g.Path)).Select(g => Path.GetFileName(g.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (taken.Count > 0)
                Add(found, PcLevel.Bad, L.T("Защитник Windows убрал файлы: {0}", Names(taken)),
                    L.T("Откройте «Безопасность Windows», «Защита от вирусов и угроз», «Журнал защиты». Там видно, за что. Возвращайте файл, только если скачали его из надёжного места: антивирус мог быть и прав."));
            if (facts.Guard.Any(g => g.Folder))
                Add(found, PcLevel.Bad, L.T("Windows не даёт игре или лаунчеру записывать файлы"),
                    L.T("Включён «Контролируемый доступ к папкам». Проще всего перенести игру и лаунчер из «Документов» или с рабочего стола в обычную папку, например C:\\Games."));

            if (facts.Game != null && facts.Files != null)
            {
                var gone = facts.Files.Where(f => FileCheck.IsCode(f.Target) && !File.Exists(Path.Combine(facts.Game, f.Target)) && !File.Exists(Path.Combine(facts.Game, f.Target) + Mods.Disabled))
                    .Select(f => Path.GetFileName(f.Target)).Except(taken, StringComparer.OrdinalIgnoreCase).ToList();
                if (gone.Count > 0)
                    Add(found, PcLevel.Bad, L.T("В игре нет нужных файлов: {0}", Names(gone)),
                        L.T("Их мог убрать антивирус.") + (name.Length > 0 ? " " + L.T("У вас стоит {0}.", name) : "") + " " + L.T("Посмотрите его карантин, а потом нажмите «Починить» в разделе «Файлы игры». Если файлы снова пропадут, дело точно в нём."));
            }
            if (found.Count == before) Add(found, PcLevel.Good, L.T("Антивирус игре не мешает"), name.Length > 0 ? L.T("Следов нет. У вас стоит {0}.", name) : "");
        }

        private static string Names(List<string> all) { return string.Join(", ", all.Take(4)) + (all.Count > 4 ? L.T(" и ещё {0}", all.Count - 4) : ""); }

        private static List<string> ReadAntiviruses()
        {
            var names = new List<string>();
            try
            {
                using (var search = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName FROM AntiVirusProduct"))
                {
                    search.Options.Timeout = TimeSpan.FromSeconds(5);
                    foreach (var o in search.Get()) using (o) names.Add(o["displayName"] + "");
                }
            }
            catch (Exception) { } // на серверной Windows этого раздела нет. Без названия можно обойтись
            return names.Where(n => n.Length > 0).Distinct().ToList();
        }

        private const string GuardLog = "Microsoft-Windows-Windows Defender/Operational";

        /// <summary>Записи Защитника за две недели, которые касаются этих папок. Остальные не запоминаются.</summary>
        private static List<GuardRecord> ReadGuard(List<string> folders)
        {
            var records = new List<GuardRecord>();
            // 1116 и 1117: нашёл угрозу и что с ней сделал. 1123: не дал программе изменить защищённую папку.
            const string query = "*[System[(EventID=1116 or EventID=1117 or EventID=1123) and TimeCreated[timediff(@SystemTime) <= 1209600000]]]";
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery(GuardLog, PathType.LogName, query) { ReverseDirection = true }))
                    for (var i = 0; i < 300; i++)
                        using (var e = reader.ReadEvent())
                        {
                            if (e == null) break;
                            records.AddRange(ParseGuard(e.Id, e.ToXml(), folders));
                        }
            }
            catch (EventLogException) { } // стоит другой антивирус или журнал закрыт
            catch (UnauthorizedAccessException) { }
            return records;
        }

        internal static List<GuardRecord> ParseGuard(int id, string xml, List<string> folders)
        {
            var records = new List<GuardRecord>();
            var file = new System.Xml.XmlDocument { XmlResolver = null };
            file.LoadXml(xml);
            Func<string, string> field = name => { var n = file.SelectSingleNode("//*[local-name()='Data'][@Name='" + name + "']"); return n == null ? "" : n.InnerText; };
            Func<string, bool> ours = path => folders.Any(f => path.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
            if (id == 1123)
            {
                // Защищённая папка может быть и чужой, поэтому смотрим, кому именно помешали.
                var process = field("Process Name");
                if (ours(process)) records.Add(new GuardRecord { Folder = true, Path = field("Path") });
                return records;
            }
            // «file:_C:\Games\...\x.asi; containerfile:_...»
            foreach (Match m in Regex.Matches(field("Path"), @"(?:^|;\s*)file:_([^;]+?)(?:->[^;]*)?(?=;|$)", RegexOptions.IgnoreCase))
                if (ours(m.Groups[1].Value.Trim())) records.Add(new GuardRecord { Path = m.Groups[1].Value.Trim() });
            return records;
        }
    }
}
