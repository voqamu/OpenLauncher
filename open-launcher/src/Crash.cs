// Помощь при вылетах: по коду выхода и журналам решает, вылетела ли игра, и ищет вероятного виновника.
//
// Что читается, и только на этом компьютере:
//   - код, с которым закрылась игра;
//   - записи Windows о сбоях (журнал «Приложение», события 1000 и 1002);
//   - moonloader\moonloader.log: какой скрипт загружался или остановился с ошибкой;
//   - !GAMELOG.txt: журнал самой игры, в нём видно обычный выход и место сбоя;
//   - папка crashlog: отчёт, который игра пишет при вылете. Windows о таком вылете обычно не знает.
// Чат-логи не открываются. Ничего никуда не отправляется.
//
// Ошибка скрипта сама по себе игру не роняет, поэтому виновником он называется, только если всё случилось почти сразу.
// Нет явных признаков, значит, «не удалось определить».
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace OpenLauncher
{
    /// <summary>Unclear: игру закрыли силой или она вылетела, различить нельзя.</summary>
    public enum EndKind { Normal, Unclear, Crash, Hang }

    public enum CulpritKind { Unknown, Script, Scripts, ModernCore, OwnDll, Plugin, Driver }

    /// <summary>Запись Windows о сбое игры.</summary>
    public sealed class WindowsRecord
    {
        public bool Hang;
        public string Module = "", ModulePath = "", Code = "", Offset = "";
        public DateTime Time; // UTC

        /// <summary>Ищет запись об этом запуске. null, если её нет: у игры есть свой обработчик сбоев, и до Windows они доходят не всегда.</summary>
        public static WindowsRecord Find(GameRun run)
        {
            if (run.ProcessId == 0) return null;
            var query = "*[System[(EventID=1000 or EventID=1002) and Provider[@Name='Application Error' or @Name='Application Hang'] and TimeCreated[@SystemTime>='" +
                run.Started.ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture) + "']]]";
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, query)))
                    for (var i = 0; i < 500; i++)
                        using (var e = reader.ReadEvent())
                        {
                            if (e == null) return null;
                            var found = Parse(e.Id, e.Properties.Select(p => p.Value).ToList(), run.ProcessId);
                            if (found == null) continue;
                            found.Time = (e.TimeCreated ?? DateTime.Now).ToUniversalTime();
                            return found;
                        }
            }
            catch (EventLogException) { } // журнал выключен или закрыт для чтения
            catch (UnauthorizedAccessException) { }
            return null;
        }

        /// <summary>Поля идут в одном порядке на любом языке Windows. Номер программы бывает и числом, и строкой в шестнадцатеричном виде.</summary>
        internal static WindowsRecord Parse(int id, IList<object> fields, int process)
        {
            var hang = id == 1002;
            if (fields.Count < (hang ? 3 : 9) || !Launch.GameExe.Equals(fields[0] as string, StringComparison.OrdinalIgnoreCase)) return null;
            var number = fields[hang ? 2 : 8];
            int pid;
            var text = number as string;
            if (text != null)
            {
                if (!int.TryParse(text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.Substring(2) : text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pid)) return null;
            }
            else pid = Convert.ToInt32(number);
            if (pid != process) return null;
            if (hang) return new WindowsRecord { Hang = true };
            return new WindowsRecord { Module = fields[3] + "", Code = Hex(fields[6]), Offset = Hex(fields[7]), ModulePath = fields.Count > 11 ? fields[11] + "" : "" };
        }

        private static string Hex(object value)
        {
            var text = (value + "").ToLowerInvariant();
            if (text.StartsWith("0x")) text = text.Substring(2);
            return Regex.IsMatch(text, @"\A[0-9a-f]{1,16}\z") ? text : "";
        }
    }

    public sealed class CrashReport
    {
        public EndKind Kind;
        public CulpritKind Who;
        /// <summary>Имя файла виновника или пусто.</summary>
        public string Culprit = "";
        /// <summary>Вывод одной фразой.</summary>
        public string Verdict = "";
        public readonly List<string> Facts = new List<string>(), Advice = new List<string>();
        public bool CanSkipScripts;
        /// <summary>Игра поработала не меньше WorkedMinutes и точно закрылась сама. Для «Вернуть как было», см. ScriptSets.cs.</summary>
        public bool Worked;
        public DateTime Started;
        public string Project;

        public string Title
        {
            get
            {
                var old = DateTime.UtcNow - Started > TimeSpan.FromHours(12) ? L.T(", запуск ") + Started.ToLocalTime().ToString(L.T("dd.MM в HH:mm")) : "";
                return (Kind == EndKind.Hang ? L.T("Игра зависла") : L.T("Игра вылетела")) + old;
            }
        }

        /// <summary>Отчёт, которым можно поделиться: без ников, путей и чата.</summary>
        public string ToText(string launcherVersion, IEnumerable<string> names)
        {
            var lines = new List<string> { Title + ". " + Verdict, "", L.T("Что известно:") };
            lines.AddRange(Facts.Select(f => "- " + f));
            lines.Add("");
            lines.Add(L.T("Проект: ") + Project + ", Open Launcher " + launcherVersion + ", Windows " + Environment.OSVersion.Version.ToString(3));
            return Privacy.Clean(string.Join("\r\n", lines), names);
        }
    }

    public static class Privacy
    {
        // С пробелами, потому что они бывают и в именах папок. Лишнее слово после пути пропадёт, зато путь не останется.
        private static readonly Regex Paths = new Regex(@"(?:[A-Za-z]:|\\)[\\/][^\r\n""'<>|*?]*");

        /// <summary>Убирает пути, ники и имя пользователя Windows.</summary>
        public static string Clean(string text, IEnumerable<string> names)
        {
            text = Paths.Replace(text, L.T("<путь>"));
            foreach (var name in names.Concat(new[] { Environment.UserName, Environment.MachineName }).Where(n => n != null && n.Length > 2).OrderByDescending(n => n.Length))
                text = Regex.Replace(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])", L.T("<имя>"), RegexOptions.IgnoreCase);
            return text;
        }
    }

    public static class CrashReader
    {
        /// <summary>Настолько близко к вылету ошибка скрипта считается признаком, а не совпадением.</summary>
        private const int NearSeconds = 10;
        /// <summary>Игру, закрытую раньше, могли закрыть как раз из-за сломанного скрипта.</summary>
        internal const int WorkedMinutes = 3;

        // ---------- Вылет или выход ----------

        /// <param name="exit">Код выхода или null, если его не видели.</param>
        /// <param name="ended">Когда игра закрылась, по UTC, или null.</param>
        /// <param name="record">Запись Windows или null.</param>
        /// <param name="official">Имена из официального списка файлов или null, если списка нет.</param>
        public static CrashReport Read(GameRun run, string game, uint? exit, DateTime? ended, WindowsRecord record, HashSet<string> official)
        {
            var report = new CrashReport { Started = run.Started, Project = Project.ById(run.Project).Title };
            var gameLog = run.Shared ? null : LogFile.Read(Path.Combine(game, "!GAMELOG.txt"), run.Started);
            var scriptLog = run.Shared || run.NoScripts ? null : LogFile.Read(Path.Combine(Mods.FolderOf(game), MoonLoader.LogName), run.Started);

            var mark = gameLog == null ? null : GameMark.Find(gameLog);
            if (mark == null && !run.Shared) mark = GameMark.FromReport(game, run.Started); // журнала может не быть
            var closed = gameLog != null && gameLog.Lines.Skip(mark == null ? 0 : mark.Line).Any(l => Regex.IsMatch(l, @"ExitProcess intercepted, exit code 0\b"));
            report.Kind = KindOf(exit, record, mark != null, closed);
            var played = ended != null ? (ended.Value - run.Started).TotalSeconds : gameLog != null ? Before(gameLog.Last, run.Started.ToLocalTime().TimeOfDay) : 0;
            report.Worked = report.Kind == EndKind.Normal && (closed || exit == 0) && played >= WorkedMinutes * 60;
            if (report.Kind == EndKind.Normal || report.Kind == EndKind.Unclear) return report;

            report.CanSkipScripts = !run.NoScripts && MoonLoader.IsInstalled(game);
            var moment = record != null ? record.Time.ToLocalTime().TimeOfDay : mark != null ? mark.Time : gameLog != null ? gameLog.Last : ended != null ? ended.Value.ToLocalTime().TimeOfDay : (TimeSpan?)null;
            // Игра может ещё долго показывать окно с ошибкой, поэтому время сбоя точнее, чем время закрытия.
            if (record == null && mark != null) report.Facts.Add(L.T("Игра вылетела через ") + Length(TimeSpan.FromSeconds(Before(mark.Time, run.Started.ToLocalTime().TimeOfDay))) + L.T(" после запуска."));
            else if (ended != null) report.Facts.Add((report.Kind == EndKind.Hang ? L.T("Игра проработала ") : L.T("Игра закрылась через ")) + Length(ended.Value - run.Started) + (report.Kind == EndKind.Hang ? "." : L.T(" после запуска.")));

            var module = Module(record, mark, game);
            var place = module == null ? Place.Unknown : PlaceOf(module, game, official);
            if (module != null) report.Facts.Add((record != null ? L.T("Windows записала сбой в файле ") : L.T("В журнале игры сбой отмечен в файле ")) + Path.GetFileName(module) + Explain(place) + ".");
            var code = record != null && record.Code.Length > 0 ? record.Code : record == null && mark != null && mark.Code.Length > 0 ? mark.Code : exit != null && exit > 0xFFFF ? exit.Value.ToString("x8") : "";
            if (code.Length > 0) report.Facts.Add(L.T("Код ошибки: 0x") + code + CodeText(code) + (record != null && record.Offset.Length > 0 ? L.T(", смещение 0x") + record.Offset : record == null && mark != null && mark.Offset.Length > 0 ? L.T(", смещение 0x") + mark.Offset : "") + ".");
            var rejected = gameLog == null ? 0 : gameLog.Lines.Count(l => l.Contains("LoadObject: rejected model"));
            var broken = rejected >= 100;
            if (broken) report.Facts.Add(L.T("Перед вылетом игра не приняла моделей: ") + rejected + L.T(". Похоже, её данные загрузились не полностью."));

            var scripts = scriptLog == null ? null : ScriptLog.Parse(scriptLog.Lines);
            var suspect = scripts == null ? null : scripts.Suspect(moment, NearSeconds);
            if (scripts != null) report.Facts.AddRange(scripts.Facts(moment, NearSeconds));
            if (run.NoScripts) report.Facts.Add(L.T("Скрипты в этот раз были выключены, значит, дело не в них."));
            if (run.Shared) report.Facts.Add(L.T("Одновременно работала ещё одна игра. Журналы у них общие, поэтому в разбор не вошли."));
            if (PcCheck.IsLibraryCode(code)) NotStarted(report);
            else Decide(report, module == null ? "" : Path.GetFileName(module), place, suspect, broken, ModernCoreIn(game));
            return report;
        }

        /// <summary>Ждёт, пока игра закроется, и разбирает, что случилось. null, если папки игры больше нет.</summary>
        /// <param name="process">Игра или null, если она уже закрылась.</param>
        public static CrashReport Judge(GameRun run, GameProcess process, string launcher)
        {
            var exit = run.Wait(process);
            var ended = process == null ? (DateTime?)null : DateTime.UtcNow;
            var game = Portable.FromSaved(run.Game, launcher);
            if (game == null) return null;
            var record = WindowsRecord.Find(run);
            for (var i = 0; i < 5 && record == null && exit != null && KindOf(exit, null, false, false) != EndKind.Normal; i++)
            {
                Thread.Sleep(1000); // Windows пишет о сбое не сразу
                record = WindowsRecord.Find(run);
            }
            return Read(run, game, exit, ended, record, Official(launcher, Project.ById(run.Project)));
        }

        private static HashSet<string> Official(string launcher, Project project)
        {
            try
            {
                var path = FileList.SavedPath(launcher, project);
                return File.Exists(path) ? GameUpdate.Names(File.ReadAllText(path)) : null;
            }
            catch (Exception) { return null; } // список испорчен, обойдёмся без него
        }

        internal static EndKind KindOf(uint? exit, WindowsRecord record, bool mark, bool closed)
        {
            if (closed) return EndKind.Normal; // игра сама начала закрываться. Сбой после этого игроку уже не мешает
            if (record != null) return record.Hang ? EndKind.Hang : EndKind.Crash;
            if (exit == 0xCFFFFFFF) return EndKind.Hang; // так Windows закрывает зависшие программы
            if (mark) return EndKind.Crash;
            if (exit == null || exit == 0) return EndKind.Normal; // не видели или вышли как обычно
            // Выключение компьютера, выход из Windows, Ctrl+C.
            if (exit == 0x40010004 || exit == 0xC000013A || exit == 0xC000026B || exit == 0xC0000142) return EndKind.Normal;
            if (exit == 1 || exit == 0xFFFFFFFF) return EndKind.Unclear; // так закрывает и диспетчер задач
            return EndKind.Crash;
        }

        // ---------- Кто виноват ----------

        private static bool ModernCoreIn(string game)
        {
            try { return ModernCore.Installed(game).Count > 0; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>До скриптов и видеокарты дело не дошло: Windows не смогла собрать программу целиком.</summary>
        private static void NotStarted(CrashReport report)
        {
            report.CanSkipScripts = false;
            report.Verdict = L.T("Игра не смогла запуститься: Windows не нашла нужную библиотеку или она повреждена.");
            report.Advice.Add(L.T("Откройте раздел «Файлы игры» и нажмите «Проверить компьютер»: лаунчер покажет, чего не хватает."));
            report.Advice.Add(L.T("Нажмите «Починить» в разделе «Файлы игры»: лаунчер проверит файлы игры и заменит повреждённые."));
        }

        /// <param name="broken">Игра загрузила свои данные не полностью.</param>
        private static void Decide(CrashReport report, string module, Place place, ScriptLog.Trouble suspect, bool broken, bool modernCore)
        {
            var try1 = L.T("Нажмите «Запустить без скриптов». Если игра перестанет вылетать, дело в скриптах: выключите их в разделе «Моды» и включайте по одному.");
            var repair = L.T("Нажмите «Починить» в разделе «Файлы игры»: лаунчер проверит файлы игры и заменит повреждённые.");
            if (place == Place.ModernCore || place == Place.OwnDll || place == Place.Plugin)
            {
                report.Who = place == Place.ModernCore ? CulpritKind.ModernCore : place == Place.OwnDll ? CulpritKind.OwnDll : CulpritKind.Plugin;
                report.Culprit = module;
                report.Verdict = L.T("Сбой случился в файле ") + module + L.T(", вероятно, виноват он.");
                report.Advice.Add(place == Place.ModernCore ? L.T("Выключите ModernCore в настройках игры и попробуйте снова.")
                    : place == Place.OwnDll ? L.T("Выключите «Загружать свои DLL» или уберите этот файл из папки ") + Preload.FolderName + "."
                    : L.T("Это не файл игры, его ставили отдельно. Обновите его или на время уберите из папки игры."));
            }
            else if (suspect != null)
            {
                report.Who = CulpritKind.Script;
                report.Culprit = suspect.File;
                report.Verdict = L.T("Вероятно, виноват скрипт ") + suspect.File + ".";
                report.Advice.Add(L.T("Выключите его в разделе «Моды»") + (report.CanSkipScripts ? L.T(" или сначала проверьте догадку кнопкой «Запустить без скриптов».") : "."));
            }
            else if (place == Place.Scripts)
            {
                report.Who = CulpritKind.Scripts;
                report.Verdict = L.T("Вероятно, виноват один из скриптов MoonLoader, но какой, не видно.");
                report.Advice.Add(report.CanSkipScripts ? try1 : L.T("Выключите скрипты в разделе «Моды» и включайте по одному."));
            }
            else if (place == Place.Driver)
            {
                report.Who = CulpritKind.Driver;
                report.Culprit = module;
                report.Verdict = L.T("Вероятно, дело в видеокарте или её драйвере.");
                report.Advice.Add(L.T("Обновите драйвер видеокарты. Если включены ModernCore, HDR или трава, выключите их."));
                if (report.CanSkipScripts) report.Advice.Add(try1);
            }
            else
            {
                report.Verdict = L.T("Из-за чего, определить не удалось.");
                if (broken) report.Advice.Add(L.T("Запустите игру ещё раз: такой сбой при загрузке бывает разовым."));
                if (modernCore) report.Advice.Add(L.T("Если вылеты повторяются, выключите ModernCore: это бета, и она вмешивается в графику."));
                if (report.CanSkipScripts) report.Advice.Add(try1);
                report.Advice.Add(repair);
            }
        }

        private enum Place { Unknown, Game, System, Driver, Scripts, Sampfuncs, ModernCore, OwnDll, Plugin }

        private static readonly Regex Drivers = new Regex(@"\A(nvd3dum|nvwgf2um|nvldumd|nvoglv|nvgpucomp|atidxx|atiumd|aticfx|atiu|amdxn|amdxx|amdxc|amdvlk|igd|igc|igxe|ig\d)[\w.-]*\.dll\z", RegexOptions.IgnoreCase);

        /// <summary>Файл, в котором случился сбой: полный путь, если он известен.</summary>
        private static string Module(WindowsRecord record, GameMark mark, string game)
        {
            if (record != null)
            {
                if (record.Module.Length == 0 || record.Module.Equals("unknown", StringComparison.OrdinalIgnoreCase)) return null;
                return record.ModulePath.Length > 0 ? record.ModulePath : record.Module;
            }
            if (mark == null) return null;
            // Первым в списке часто стоит системный файл, через который прошла ошибка. Он ни о чём не говорит.
            return mark.Modules.FirstOrDefault(m => PlaceOf(m, game, null) != Place.System) ?? mark.Modules.FirstOrDefault();
        }

        private static Place PlaceOf(string module, string game, HashSet<string> official)
        {
            var name = Path.GetFileName(module);
            Func<string, bool> inside = folder => module.StartsWith(Path.Combine(game, folder) + "\\", StringComparison.OrdinalIgnoreCase);
            if (name.Equals(Launch.GameExe, StringComparison.OrdinalIgnoreCase) || name.Equals("samp.dll", StringComparison.OrdinalIgnoreCase)) return Place.Game;
            if (name.Equals(MoonLoader.AsiName, StringComparison.OrdinalIgnoreCase) || name.Equals("lua51.dll", StringComparison.OrdinalIgnoreCase) || inside(Mods.FolderName)) return Place.Scripts;
            if (name.StartsWith("SAMPFUNCS", StringComparison.OrdinalIgnoreCase)) return Place.Sampfuncs;
            if (name.IndexOf("ModernCore", StringComparison.OrdinalIgnoreCase) >= 0) return Place.ModernCore;
            if (inside(Preload.FolderName)) return Place.OwnDll;
            if (Drivers.IsMatch(name)) return Place.Driver;

            var root = Path.GetFullPath(game).TrimEnd('\\') + "\\";
            string target = null;
            if (module.StartsWith(root, StringComparison.OrdinalIgnoreCase)) target = module.Substring(root.Length);
            else if (!Path.IsPathRooted(module))
            {
                if (File.Exists(Path.Combine(root, name))) target = name;
                else if (File.Exists(Path.Combine(root, Preload.FolderName, name))) return Place.OwnDll;
            }
            if (target == null) return Place.System;
            // Без официального списка нельзя сказать, чей это файл, поэтому и винить его нельзя.
            return official == null ? Place.Unknown : official.Contains(target) ? Place.Game : Place.Plugin;
        }

        private static string Explain(Place place)
        {
            switch (place)
            {
                case Place.Game: return L.T(", это часть самой игры");
                case Place.System: return L.T(". Это общий файл Windows, на виновника он не указывает");
                case Place.Driver: return L.T(", это драйвер видеокарты");
                case Place.Scripts: return L.T(", он нужен скриптам");
                case Place.Sampfuncs: return L.T(", им пользуются и игра, и скрипты");
                default: return "";
            }
        }

        private static string CodeText(string code)
        {
            switch (code)
            {
                case "c0000135": return L.T(" (не найдена библиотека)");
                case "c000007b": return L.T(" (библиотека повреждена или не той разрядности)");
                case "c0000005": return L.T(" (обращение к чужой памяти)");
                case "c0000017": return L.T(" (не хватило памяти)");
                case "c00000fd": return L.T(" (переполнение стека)");
                case "c0000374": return L.T(" (повреждена память программы)");
                case "c0000409": return L.T(" (программа остановила себя сама)");
                case "e06d7363": return L.T(" (ошибка в коде на C++)");
                default: return "";
            }
        }

        internal static string Length(TimeSpan time)
        {
            var seconds = Math.Max(0, (long)time.TotalSeconds);
            return seconds < 60 ? seconds + L.T(" с") : seconds < 3600 ? seconds / 60 + L.T(" мин") : seconds / 3600 + L.T(" ч ") + seconds % 3600 / 60 + L.T(" мин");
        }

        /// <summary>Сколько секунд прошло от события до вылета. В журналах нет даты, поэтому полночь учитывается отдельно.</summary>
        internal static int Before(TimeSpan moment, TimeSpan time)
        {
            var seconds = (int)(moment - time).TotalSeconds;
            if (seconds < -43200) seconds += 86400;
            if (seconds > 43200) seconds -= 86400;
            return Math.Max(0, seconds);
        }
    }

    /// <summary>Конец журнала. Большие журналы целиком не читаются.</summary>
    internal sealed class LogFile
    {
        private const int Tail = 2000000;
        private static readonly Regex Clock = new Regex(@"\A\uFEFF?\[?(\d\d):(\d\d):(\d\d)");

        public List<string> Lines;
        public TimeSpan Last;

        /// <summary>null, если журнала нет или он от другого запуска: например, потом игру открыл официальный лаунчер.</summary>
        public static LogFile Read(string path, DateTime started)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.LastWriteTimeUtc < started.AddSeconds(-5)) return null;
                string head, tail;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    head = Part(f, 0, 4096);
                    tail = f.Length <= Tail ? Part(f, 0, Tail) : Part(f, f.Length - Tail, Tail);
                }
                var first = head.Split('\n').Select(Time).FirstOrDefault(t => t != null);
                if (first == null) return null;
                var late = (first.Value - started.ToLocalTime().TimeOfDay).TotalSeconds;
                if (late < -43200) late += 86400;
                if (late > 43200) late -= 86400;
                if (late < -5 || late > 600) return null;
                var lines = tail.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
                return new LogFile { Lines = lines, Last = lines.AsEnumerable().Reverse().Select(Time).FirstOrDefault(t => t != null) ?? first.Value };
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static string Part(FileStream f, long from, int size)
        {
            f.Position = from;
            var bytes = new byte[(int)Math.Min(size, f.Length - from)];
            var n = 0;
            for (int read; n < bytes.Length && (read = f.Read(bytes, n, bytes.Length - n)) > 0; ) n += read;
            // Начало и конец куска могли попасть на середину буквы.
            var start = from == 0 ? 0 : Array.IndexOf(bytes, (byte)'\n', 0, n) + 1;
            var end = n == 0 ? 0 : Array.LastIndexOf(bytes, (byte)'\n', n - 1, n) + 1;
            if (end <= start) end = n;
            return Mods.Decode(bytes.Skip(start).Take(end - start).ToArray());
        }

        internal static TimeSpan? Time(string line)
        {
            var m = Clock.Match(line);
            if (!m.Success) return null;
            return new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        }
    }

    /// <summary>
    /// Запись о сбое в журнале игры. Сейчас игра пишет «Exception c0000005(0) at 0x...» и «Find crash module: файл; offset: ...».
    /// Этот вид нигде не описан и может поменяться, поэтому подходят и другие слова об исключении и строки вида «файл.dll+0x1234».
    /// </summary>
    internal sealed class GameMark
    {
        public int Line;
        public TimeSpan Time;
        public List<string> Modules = new List<string>();
        public string Code = "", Offset = "";

        private static readonly Regex CodeText = new Regex(@"exception (?:0x)?([0-9a-f]{8})\b", RegexOptions.IgnoreCase);
        private static readonly Regex Named = new Regex(@"Find crash module: ([^;\\/:]+); offset: (?:0x)?([0-9a-f]{1,16})\b", RegexOptions.IgnoreCase);

        /// <summary>
        /// Краткий отчёт crashlog\last_crash.json. Игра удаляет его при следующем запуске.
        /// null, если его нет или он не об этом запуске: время вылета минус время в игре должно совпасть с запуском.
        /// </summary>
        public static GameMark FromReport(string game, DateTime started)
        {
            try
            {
                var file = new FileInfo(Path.Combine(game, "crashlog", "last_crash.json"));
                if (!file.Exists || file.Length > 100000) return null;
                var data = Json.Parse(File.ReadAllText(file.FullName));
                if (data == null) return null;
                DateTime time; TimeSpan played;
                if (!DateTime.TryParse(FileCheck.Text(data, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out time)) return null;
                if (!TimeSpan.TryParse(FileCheck.Text(data, "playtime"), CultureInfo.InvariantCulture, out played)) return null;
                if (Math.Abs((time - played - started).TotalSeconds) > 60) return null;
                var mark = new GameMark { Time = time.ToLocalTime().TimeOfDay };
                var module = FileCheck.Text(data, "module_name");
                if (FileCheck.IsSafeName(module)) mark.Modules.Add(module);
                var offset = Regex.Match(FileCheck.Text(data, "module_offset") ?? "", @"\A(?:0x)?([0-9a-fA-F]{1,16})\z");
                mark.Offset = offset.Groups[1].Value.ToLowerInvariant();
                return mark;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (FormatException) { return null; }
        }

        private static readonly Regex Crash = new Regex(@"unhandled exception|exception (code|address|at|(0x)?[0-9a-f]{8})\b|access violation|\bcrash(ed)?( at| in|:| address| report)|\b(0x)?c0000005\b", RegexOptions.IgnoreCase);
        // Обычные строки каждого запуска и сообщения интерфейса, где может быть любой текст.
        private static readonly Regex Usual = new Regex(@"crashlog|crashes\.asi|ExceptionFilter|exception handler|AntiCrasher|CEF|\bHook\b", RegexOptions.IgnoreCase);
        private static readonly Regex Module = new Regex(@"(?<![\w.$-])([\w$@.()-]+\.(?:asi|dll|exe|cleo|sf))""?\s*[+!:]\s*(?:0x)?[0-9a-f]+", RegexOptions.IgnoreCase);

        public static GameMark Find(LogFile log)
        {
            var line = log.Lines.FindLastIndex(l => Crash.IsMatch(l) && !Usual.IsMatch(l));
            if (line < 0) return null;
            // Одно сообщение может занимать несколько строк: берём первую.
            while (line > 0 && Crash.IsMatch(log.Lines[line - 1]) && !Usual.IsMatch(log.Lines[line - 1])) line--;
            var mark = new GameMark { Line = line, Time = log.Lines.Take(line + 1).Reverse().Select(LogFile.Time).FirstOrDefault(t => t != null) ?? log.Last };
            mark.Code = CodeText.Match(log.Lines[line]).Groups[1].Value.ToLowerInvariant();
            // Игра сама назвала файл: он важнее всех остальных рядом.
            var named = log.Lines.Skip(line).Take(60).Select(l => Named.Match(l)).FirstOrDefault(m => m.Success);
            if (named != null)
            {
                mark.Modules.Add(named.Groups[1].Value);
                mark.Offset = named.Groups[2].Value.ToLowerInvariant();
                return mark;
            }
            foreach (var l in log.Lines.Skip(line).Take(60).Where(l => !Usual.IsMatch(l)))
                foreach (Match m in Module.Matches(l))
                    if (!mark.Modules.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) mark.Modules.Add(m.Groups[1].Value);
            return mark;
        }
    }

    /// <summary>Разбор moonloader.log: что делали скрипты перед вылетом.</summary>
    internal sealed class ScriptLog
    {
        public sealed class Trouble
        {
            public string File, Error = "";
            public TimeSpan Time;
            /// <summary>Скрипт вызвал функцию игры, и она закончилась исключением.</summary>
            public bool Opcode;
        }

        /// <summary>Скрипт, который начал загружаться и не закончил, или null.</summary>
        public string Loading;
        public readonly List<Trouble> Troubles = new List<Trouble>();

        private static readonly Regex Entry = new Regex(@"\A\[(\d\d:\d\d:\d\d)[.\d]*\]\s+\((\w+)\)\s*(.*)\z");
        // Только стандартные ошибки Lua: в остальных автор скрипта мог написать что угодно, в том числе ник или строку чата.
        private static readonly Regex Known = new Regex(@"attempt to (?:index|call|compare|concatenate|perform arithmetic on|get length of)(?: (?:global|local|field|upvalue|method) '\w+')?(?: (?:a|two) \w+ values?| \(a \w+ value\))?" +
            @"|module '[\w.\\/-]+' not found|bad argument #\d+ to '\w+'|not enough memory|stack overflow|cannot resume dead coroutine|opcode '[0-9A-Fa-f]{4}' call caused an unhandled exception");

        public static ScriptLog Parse(List<string> lines)
        {
            var log = new ScriptLog();
            var loading = new Stack<string>(); // один скрипт может загрузить другой
            var byAddress = new Dictionary<string, string>();
            var byName = new Dictionary<string, string>();
            var errors = new Dictionary<string, string>();
            foreach (var line in lines)
            {
                var m = Entry.Match(line);
                if (!m.Success) continue;
                string kind = m.Groups[2].Value, text = m.Groups[3].Value;
                var time = TimeSpan.Parse(m.Groups[1].Value);
                Match x;
                if (kind == "system" && (x = Regex.Match(text, @"\ALoading script '(.+)'")).Success) loading.Push(NameOf(x.Groups[1].Value));
                else if (kind == "debug" && (x = Regex.Match(text, @"\ANew script: ([0-9A-F]+)")).Success) { if (loading.Count > 0) byAddress[x.Groups[1].Value] = loading.Peek(); }
                else if (kind == "system" && (x = Regex.Match(text, @"\A(.+): Loaded successfully")).Success) { if (loading.Count > 0) byName[x.Groups[1].Value] = loading.Pop(); }
                else if (kind == "system" && Regex.IsMatch(text, @"\A(Unloading|Session terminated|Installing post-load)")) loading.Clear();
                else if (kind == "error" && (x = Regex.Match(text, @"\A(?:(.+): )?Script died due to an error\. \(([0-9A-F]+)\)")).Success)
                {
                    string file, error, name = x.Groups[1].Value;
                    if (!byAddress.TryGetValue(x.Groups[2].Value, out file)) file = FileOf(name, byName);
                    errors.TryGetValue(name, out error);
                    if (loading.Count > 0 && loading.Peek() == file) loading.Pop();
                    if (file != null) log.Troubles.Add(new Trouble { File = file, Error = error ?? "", Time = time });
                }
                else if (kind == "error")
                {
                    var split = text.IndexOf(": ", StringComparison.Ordinal);
                    var name = split < 0 ? "" : text.Substring(0, split);
                    var error = Known.Match(text).Value;
                    errors[name] = error;
                    var file = FileOf(name, byName) ?? (loading.Count > 0 ? loading.Peek() : null);
                    if (error.StartsWith("opcode") && file != null) log.Troubles.Add(new Trouble { File = file, Error = error, Time = time, Opcode = true });
                }
            }
            log.Loading = loading.Count > 0 ? loading.Peek() : null;
            return log;
        }

        private static string NameOf(string path) { return path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1); }

        private static string FileOf(string name, Dictionary<string, string> byName)
        {
            string file;
            if (byName.TryGetValue(name, out file)) return file;
            return Regex.IsMatch(name, @"\A[^\\/:]+\.luac?\z", RegexOptions.IgnoreCase) ? name : null;
        }

        public Trouble Suspect(TimeSpan? moment, int near)
        {
            if (Loading != null) return new Trouble { File = Loading };
            return moment == null ? null : Troubles.Where(t => CrashReader.Before(moment.Value, t.Time) <= near).OrderBy(t => t.Opcode ? 1 : 0).LastOrDefault();
        }

        public IEnumerable<string> Facts(TimeSpan? moment, int near)
        {
            if (Loading != null) yield return L.T("Скрипт ") + Loading + L.T(" начал загружаться и не успел закончить.");
            // Одна ошибка может повторяться сотни раз, поэтому у каждого скрипта берётся последняя.
            foreach (var t in Troubles.GroupBy(t => t.File).Select(g => g.Last()).Reverse().Take(3))
            {
                var before = moment == null ? -1 : CrashReader.Before(moment.Value, t.Time);
                yield return L.T("Скрипт ") + t.File + (t.Opcode ? L.T(" получил ошибку от игры") : L.T(" остановился с ошибкой")) + (before < 0 ? "" : before == 0 ? L.T(" в момент вылета") : L.T(" за ") + CrashReader.Length(TimeSpan.FromSeconds(before)) + L.T(" до вылета")) +
                    (t.Error.Length > 0 ? ": " + t.Error : "") + "." + (before > near ? L.T(" Сама по себе такая ошибка игру не роняет.") : "");
            }
        }
    }
}
