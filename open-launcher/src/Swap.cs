// Лёгкие сборки: игра одна, а у каждой сборки хранятся только её отличия от официальной игры:
// моды, скрипты, их настройки и изменённые файлы. При переключении лаунчер меняет файлы местами.
//
//   builds\<сборка>\files     отличия сборки, которая сейчас не выбрана. У выбранной они лежат в самой игре.
//   builds\official           официальные файлы, которые сейчас заменены модами. Чего нет, скачивается заново.
//   builds\switch             файлы, которые переезжают прямо сейчас.
//   switch.json               журнал: записывается до первой замены и удаляется после последней.
//
// Отличия ищутся в игре в момент переключения. Поэтому всё, что игрок или игра поменяли, остаётся в той сборке, где поменяли.
//
// Если компьютер выключился посередине, лаунчер по журналу доводит замену до конца, а если не выходит, возвращает как было.
// Что уже сделано, видно по самим файлам: каждый лежит либо на старом месте, либо на новом. Пока журнал есть, игра не запускается.
// Журналы игры, чат-логи и скриншоты общие для всех сборок и не переезжают.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    /// <summary>Один переезд: файл игры и место, где он лежит вне игры, от папки лаунчера.</summary>
    public sealed class SwapMove
    {
        public string Target { get; set; }
        public string Store { get; set; }
    }

    public sealed class SwapJournal
    {
        public string Project { get; set; }
        public string Game { get; set; }
        public string FromId { get; set; }
        public string ToId { get; set; }
        /// <summary>Замена не удалась, и файлы возвращаются назад.</summary>
        public bool Back { get; set; }
        /// <summary>Из игры и в игру.</summary>
        public List<SwapMove> Out { get; set; }
        public List<SwapMove> In { get; set; }
    }

    /// <summary>Что ещё нужно помнить о сборке, кроме самих файлов.</summary>
    public sealed class SwapContent
    {
        /// <summary>Официальные файлы, которых в этой сборке нет: игрок их убрал или выключил.</summary>
        public List<string> Absent { get; set; }
        /// <summary>Размер и время изменённых официальных файлов: по ним без интернета видно, что это прежние моды, а не обновление игры.</summary>
        public Dictionary<string, string> Marks { get; set; }
    }

    /// <summary>Подготовленная замена. В игре пока ничего не изменилось.</summary>
    public sealed class SwapPlan
    {
        public string Game;
        public Project Project;
        public GameBuild From, To;
        /// <summary>Отличия нынешней сборки.</summary>
        public List<string> Own = new List<string>();
        public SwapContent Content;
        /// <summary>Официальные файлы, которые нужно вернуть в игру, и те из них, которые придётся скачать.</summary>
        public List<GameFile> Official = new List<GameFile>(), Missing = new List<GameFile>();
        /// <summary>Файлы новой сборки.</summary>
        public List<string> Incoming = new List<string>();
        /// <summary>Файлы, которые уступают место новой сборке, но к прежней не относятся, и как их назвать в builds\official.</summary>
        public Dictionary<string, string> Aside = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public static class Swap
    {
        public const string JournalName = "switch.json";
        private const string FilesName = "files", ContentName = "content.json", OfficialName = "official", TempName = "switch", Moving = ".moving", Other = "other-";

        /// <summary>Проверки вызывают здесь «выключение компьютера»: перед каждым действием с файлом.</summary>
        internal static Action Step = () => { };
        /// <summary>Проверки притворяются, что игра и лаунчер на разных дисках.</summary>
        internal static bool AlwaysCopy = false;

        // ---------- Папки ----------

        private static string Root(string launcher) { return Path.Combine(launcher, Builds.FolderName); }
        public static string Home(string launcher, string id) { return Path.Combine(Root(launcher), id); }
        public static string FilesOf(string launcher, string id) { return Path.Combine(Home(launcher, id), FilesName); }
        private static string Pool(string launcher) { return Path.Combine(Root(launcher), OfficialName); }
        private static string Temp(string launcher) { return Path.Combine(Root(launcher), TempName); }
        private static string JournalPath(string launcher) { return Path.Combine(launcher, JournalName); }

        /// <summary>Замена начата и не закончена. Игру в таком виде запускать нельзя.</summary>
        public static bool IsPending(string launcher) { return File.Exists(JournalPath(launcher)); }

        public static string NewId(string launcher, Project project, IEnumerable<GameBuild> builds)
        {
            for (var i = 1; ; i++)
            {
                var id = project.Id + "-mods-" + i;
                if (!builds.Any(b => id.Equals(b.Id, StringComparison.OrdinalIgnoreCase)) && !Directory.Exists(Home(launcher, id))) return id;
            }
        }

        /// <summary>Какие официальные файлы стоят в этой игре. Нужно, чтобы не принять устаревший файл за мод.</summary>
        public static string KnownPath(string launcher, Project project, string game)
        {
            if (Portable.IsBeside(game, launcher)) return GameUpdate.InstalledPath(launcher, project, game);
            return Path.Combine(launcher, "installed-" + project.Id + "-" + FileCheck.Fingerprint(new[] { Portable.ToSaved(game, launcher).ToLowerInvariant() }).Substring(0, 8) + ".json");
        }

        // ---------- Отличия ----------

        private static readonly string[] ModFolders = { Mods.FolderName, "modloader", "cleo", "mods", Preload.FolderName, "sampfuncs", Share.ShaderFolder };

        /// <summary>Журналы, чат-логи и скриншоты принадлежат не сборке, а игроку.</summary>
        private static bool IsCommon(ExtraFile f)
        {
            return Builds.IsJournal(f.Target) || (f.Kind == ExtraKind.Own && !ModFolders.Contains(f.Target.Split('\\')[0], StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>Находит, чем игра отличается от официальной. Ничего не меняет.</summary>
        /// <param name="files">Официальный список для той графики, которая стоит в игре.</param>
        /// <param name="official">Все имена из списка, см. GameUpdate.Names.</param>
        /// <param name="known">Дополняется файлами, которые совпали с официальными.</param>
        /// <param name="content">Чего в игре нет и отметки изменённых файлов.</param>
        /// <param name="base">Нетронутые официальные файлы.</param>
        public static List<string> Differences(string launcher, string game, List<GameFile> files, HashSet<string> official, Dictionary<string, string> known, out SwapContent content, out Dictionary<string, GameFile> @base)
        {
            if ((Path.GetFullPath(launcher).TrimEnd('\\') + "\\").StartsWith(Path.GetFullPath(game).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("лаунчер лежит внутри папки игры. Перенесите его в отдельную папку"));
            var problem = GameReset.WhyNot(game, files);
            if (problem != null) throw new IOException(problem);
            var scan = new ResetPlan { Game = game, Update = new UpdatePlan() };
            GameReset.Scan(scan, official, launcher, "");
            var own = scan.Extras.Where(e => !IsCommon(e)).Select(e => e.Target).ToList();

            var check = GameUpdate.Check(files, game, known);
            var changed = check.Own.Concat(check.KeptFiles).Concat(GameUpdate.Edited(files, game)).Select(f => f.Target).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var differ = new HashSet<string>(changed.Concat(check.Download.Select(f => f.Target)), StringComparer.OrdinalIgnoreCase);
            content = new SwapContent
            {
                // Файл убрал или выключил сам игрок. Если его просто ещё не скачали, это не отличие.
                Absent = files.Where(f => !File.Exists(Path.Combine(game, f.Target)) && (File.Exists(Path.Combine(game, f.Target) + Mods.Disabled) || known.ContainsKey(f.Target.ToLowerInvariant()))).Select(f => f.Target).ToList(),
                Marks = changed.ToDictionary(t => t.ToLowerInvariant(), t => Mark(Path.Combine(game, t)))
            };
            @base = files.Where(f => !differ.Contains(f.Target)).GroupBy(f => f.Target, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            GameReset.CheckLinks(game, own.Concat(changed));
            return own.Concat(changed).ToList();
        }

        private static string Mark(string path)
        {
            var f = new FileInfo(path);
            return f.Length + "|" + f.LastWriteTimeUtc.Ticks;
        }

        private static SwapContent ReadContent(string launcher, string id)
        {
            SwapContent c = null;
            var path = Path.Combine(Home(launcher, id), ContentName);
            if (File.Exists(path))
                try { c = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<SwapContent>(File.ReadAllText(path)); }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            c = c ?? new SwapContent();
            c.Absent = (c.Absent ?? new List<string>()).Where(IsSafe).ToList();
            c.Marks = c.Marks ?? new Dictionary<string, string>();
            return c;
        }

        public static void WriteContent(string launcher, string id, SwapContent content)
        {
            Directory.CreateDirectory(Home(launcher, id));
            SmallFile.Write(Path.Combine(Home(launcher, id), ContentName), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(content));
        }

        /// <summary>Путь из журнала или списка не выводит за пределы папки.</summary>
        private static bool IsSafe(string target) { return !string.IsNullOrEmpty(target) && target.Split('\\').All(FileCheck.IsSafeName); }

        private static List<string> Stored(string launcher, string id)
        {
            var root = FilesOf(launcher, id);
            return Directory.Exists(root) ? Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => f.Substring(root.Length + 1)).Where(f => !f.EndsWith(Moving, StringComparison.Ordinal)).ToList() : new List<string>();
        }

        /// <summary>Сколько места занимает невыбранная сборка.</summary>
        public static long SizeOf(string launcher, string id) { return Stored(launcher, id).Sum(f => new FileInfo(Path.Combine(FilesOf(launcher, id), f)).Length); }

        // ---------- Подготовка ----------

        /// <summary>Решает, что куда переедет. Ничего не меняет.</summary>
        /// <param name="fresh">Список файлов только что с сервера. Со старым списком обновление игры можно принять за мод.</param>
        public static SwapPlan Prepare(string launcher, Project project, string game, GameBuild from, GameBuild to, List<GameFile> files, HashSet<string> official, Dictionary<string, string> known, bool fresh)
        {
            var plan = new SwapPlan { Game = Path.GetFullPath(game).TrimEnd('\\'), Project = project, From = from, To = to };
            Dictionary<string, GameFile> untouched;
            plan.Own = Differences(launcher, plan.Game, files, official, known, out plan.Content, out untouched);
            if (!fresh)
            {
                var before = ReadContent(launcher, from.Id).Marks;
                if (plan.Content.Marks.Any(m => { string old; return !FileCheck.IsUserFile(m.Key) && (!before.TryGetValue(m.Key, out old) || old != m.Value); }))
                    throw new IOException(L.T("нет связи с сервером, а без свежего списка файлов не понять, что изменили вы, а что обновление игры"));
            }

            plan.Incoming = Stored(launcher, to.Id);
            var absent = new HashSet<string>(ReadContent(launcher, to.Id).Absent, StringComparer.OrdinalIgnoreCase);
            var incoming = new HashSet<string>(plan.Incoming, StringComparer.OrdinalIgnoreCase);
            var leaving = new HashSet<string>(plan.Own, StringComparer.OrdinalIgnoreCase);
            GameReset.CheckLinks(plan.Game, plan.Incoming);

            foreach (var t in plan.Incoming.Concat(absent).Distinct(StringComparer.OrdinalIgnoreCase).Where(t => !leaving.Contains(t) && File.Exists(Path.Combine(plan.Game, t))))
            {
                GameFile f;
                plan.Aside[t] = untouched.TryGetValue(t, out f) && !OldCasing.IsOurs(Path.Combine(plan.Game, t), f.Hash) ? f.Hash.ToLowerInvariant() : Other + FileCheck.Md5(Path.Combine(plan.Game, t)).ToLowerInvariant();
            }
            plan.Official = files.Where(f => (leaving.Contains(f.Target) || !File.Exists(Path.Combine(plan.Game, f.Target))) && !incoming.Contains(f.Target) && !absent.Contains(f.Target)).ToList();
            plan.Missing = plan.Official.GroupBy(f => f.Hash.ToLowerInvariant()).Select(g => g.First()).Where(f => !GameUpdate.IsStaged(Pool(launcher), f)).ToList();
            return plan;
        }

        /// <summary>Скачанные официальные файлы переходят в builds\official.</summary>
        public static void Keep(string launcher, string stage, IEnumerable<GameFile> files)
        {
            Directory.CreateDirectory(Pool(launcher));
            foreach (var f in files)
            {
                string from = Path.Combine(stage, f.Hash.ToLowerInvariant()), to = Path.Combine(Pool(launcher), f.Hash.ToLowerInvariant());
                if (!File.Exists(from)) continue;
                File.Delete(to);
                File.Move(from, to);
            }
        }

        // ---------- Замена ----------

        /// <summary>Меняет файлы. Если не получилось, возвращает всё как было и бросает исключение.</summary>
        public static void Run(string launcher, SwapPlan plan)
        {
            if (IsPending(launcher)) throw new IOException(L.T("прошлая замена файлов ещё не закончена"));
            var journal = Begin(launcher, plan);
            try { Forward(launcher, journal); }
            catch (Exception e)
            {
                try
                {
                    journal.Back = true;
                    WriteJournal(launcher, journal);
                    Backward(launcher, journal);
                }
                catch (Exception) { throw new IOException(L.T("{0}. Вернуть файлы сразу не вышло, лаунчер сделает это при следующем запуске", e.GetBaseException().Message.TrimEnd('.')), e); }
                throw;
            }
        }

        /// <summary>Готовит файлы и пишет журнал. После этого замену можно довести до конца, даже если компьютер выключится.</summary>
        internal static SwapJournal Begin(string launcher, SwapPlan plan)
        {
            Tidy(launcher);
            // Игра сейчас и есть эта сборка, значит, в её папке могут лежать только остатки прерванного создания. Не удаляем, а убираем в сторону.
            var store = FilesOf(launcher, plan.From.Id);
            if (Directory.Exists(store) && Stored(launcher, plan.From.Id).Count > 0) SetAside(launcher, store);
            WriteContent(launcher, plan.From.Id, plan.Content);

            var journal = new SwapJournal { Project = plan.Project.Id, Game = Portable.ToSaved(plan.Game, launcher), FromId = plan.From.Id, ToId = plan.To.Id, Out = new List<SwapMove>(), In = new List<SwapMove>() };
            Func<string, string, SwapMove> move = (target, path) => new SwapMove { Target = target, Store = path.Substring(Path.GetFullPath(launcher).TrimEnd('\\').Length + 1) };
            string home = Path.GetFullPath(launcher), incoming = Path.Combine(Temp(home), "in"), outgoing = Path.Combine(Temp(home), "out");
            foreach (var t in plan.Own) journal.Out.Add(move(t, Path.Combine(FilesOf(home, plan.From.Id), t)));
            var n = 0;
            foreach (var a in plan.Aside) journal.Out.Add(move(a.Key, Path.Combine(outgoing, n++ + "-" + a.Value)));
            foreach (var t in plan.Incoming) journal.In.Add(move(t, Path.Combine(FilesOf(home, plan.To.Id), t)));

            var left = plan.Official.GroupBy(f => f.Hash.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());
            var tooLong = journal.Out.Concat(journal.In).Any(m => Path.Combine(home, m.Store).Length + Moving.Length >= 260 || Path.Combine(plan.Game, m.Target).Length + Moving.Length >= 260);
            if (tooLong) throw new IOException(L.T("путь к лаунчеру слишком длинный для копии, перенесите его ближе к корню диска"));
            CheckSpace(home, plan);
            Directory.CreateDirectory(incoming);
            foreach (var f in plan.Official)
            {
                var hash = f.Hash.ToLowerInvariant();
                string from = Path.Combine(Pool(home), hash), ready = Path.Combine(incoming, n++ + "-" + hash);
                if (!File.Exists(from)) throw new IOException(L.T("не скачан файл ") + f.Target);
                // Один официальный файл бывает нужен в нескольких местах.
                if (--left[hash] > 0) File.Copy(from, ready); else File.Move(from, ready);
                if (f.Date >= 0) File.SetLastWriteTimeUtc(ready, new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(f.Date));
                journal.In.Add(move(f.Target, ready));
            }
            Step();
            WriteJournal(launcher, journal);
            return journal;
        }

        private static bool SameDrive(string a, string b) { return !AlwaysCopy && Path.GetPathRoot(Path.GetFullPath(a)).Equals(Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase); }

        /// <summary>На одном диске файлы просто получают другой путь. На разные диски они копируются, и им нужно место.</summary>
        private static void CheckSpace(string launcher, SwapPlan plan)
        {
            if (SameDrive(launcher, plan.Game)) return;
            const long spare = 200000000;
            Func<IEnumerable<string>, string, long> size = (targets, root) => targets.Sum(t => new FileInfo(Path.Combine(root, t)).Length);
            var leaving = size(plan.Own.Concat(plan.Aside.Keys), plan.Game);
            var coming = size(plan.Incoming, FilesOf(launcher, plan.To.Id)) + plan.Official.Sum(f => f.Size);
            long here = PcCheck.FreeSpace(launcher), there = PcCheck.FreeSpace(plan.Game);
            if (here >= 0 && here < leaving + spare) throw new IOException(L.T("на диске лаунчера не хватает места, нужно {0}", Share.SizeText(leaving + spare)));
            if (there >= 0 && there < coming + spare) throw new IOException(L.T("на диске с игрой не хватает места, нужно {0}", Share.SizeText(coming + spare)));
        }

        private static void WriteJournal(string launcher, SwapJournal journal)
        {
            SmallFile.Write(JournalPath(launcher), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(journal));
        }

        internal static SwapJournal ReadJournal(string launcher)
        {
            SwapJournal j = null;
            try { j = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<SwapJournal>(File.ReadAllText(JournalPath(launcher))); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (j == null || j.Game == null || j.FromId == null || j.ToId == null || j.Out == null || j.In == null || !j.Out.Concat(j.In).All(m => m != null && IsSafe(m.Target) && IsSafe(m.Store) && m.Store.StartsWith(Builds.FolderName + "\\", StringComparison.OrdinalIgnoreCase)))
                throw new IOException(L.T("журнал замены файлов {0} испорчен", JournalName));
            return j;
        }

        /// <summary>Заканчивает прерванную замену. Ничего не делает, если всё в порядке.</summary>
        public static void Recover(string launcher)
        {
            if (!IsPending(launcher)) return;
            if (Launch.IsGameRunning()) throw new IOException(L.T("сначала закройте игру"));
            var journal = ReadJournal(launcher);
            if (journal.Back) { Backward(launcher, journal); return; }
            try { Forward(launcher, journal); }
            catch (IOException) { TurnBack(launcher, journal); }
            catch (UnauthorizedAccessException) { TurnBack(launcher, journal); }
        }

        private static void TurnBack(string launcher, SwapJournal journal)
        {
            journal.Back = true;
            WriteJournal(launcher, journal);
            Backward(launcher, journal);
        }

        private static string GameOf(string launcher, SwapJournal journal)
        {
            // Среди переезжающих файлов может быть и gta_sa.exe, поэтому папка узнаётся не по нему.
            var game = Portable.FromSaved(journal.Game, launcher, f => Launch.HasGame(f) || journal.Out.Concat(journal.In).Any(m => File.Exists(Path.Combine(f, m.Target)))) ?? Portable.FromSaved(journal.Game, launcher, Directory.Exists);
            if (game == null) throw new IOException(L.T("не найдена папка с игрой {0}. Возможно, отключён диск", journal.Game));
            return game;
        }

        /// <summary>Доводит замену до конца. Можно вызвать сколько угодно раз: сделанное не повторяется.</summary>
        internal static void Forward(string launcher, SwapJournal journal)
        {
            var game = GameOf(launcher, journal);
            var coming = journal.In.ToDictionary(m => m.Target, m => Path.Combine(launcher, m.Store), StringComparer.OrdinalIgnoreCase);
            foreach (var m in journal.Out)
            {
                string here = Path.Combine(game, m.Target), there = Path.Combine(launcher, m.Store), next;
                if (!File.Exists(there)) { if (File.Exists(here)) Move(here, there); continue; }
                if (!File.Exists(here)) continue;
                // Файл есть в обоих местах: между дисками он копируется, и компьютер выключился до удаления первого.
                // Если файл новой сборки уже уехал из её папки, в игре лежит именно он, даже когда содержимое такое же, как у прежнего.
                if (coming.TryGetValue(m.Target, out next) && (!File.Exists(next) || Same(here, next))) continue;
                if (Same(here, there)) { Step(); File.Delete(here); }
            }
            foreach (var m in journal.In)
            {
                string here = Path.Combine(game, m.Target), from = Path.Combine(launcher, m.Store);
                if (!File.Exists(from)) continue;
                if (File.Exists(here))
                {
                    if (Same(here, from)) { Step(); File.Delete(from); continue; }
                    SetAside(launcher, here); // такого файла здесь не было, его кто-то создал во время замены
                }
                Move(from, here);
            }
            Step();
            Builds.SetActive(launcher, journal.Project, journal.Game, journal.ToId);
            Finish(launcher, game, journal);
        }

        /// <summary>Возвращает всё как было до замены. Тоже можно повторять.</summary>
        internal static void Backward(string launcher, SwapJournal journal)
        {
            var game = GameOf(launcher, journal);
            var gone = journal.Out.ToDictionary(m => m.Target, m => Path.Combine(launcher, m.Store), StringComparer.OrdinalIgnoreCase);
            foreach (var m in journal.In)
            {
                string here = Path.Combine(game, m.Target), back = Path.Combine(launcher, m.Store), old;
                if (!File.Exists(here)) continue;
                if (gone.TryGetValue(m.Target, out old) && !File.Exists(old)) continue; // прежний файл с места не сдвинулся
                if (!File.Exists(back)) Move(here, back);
                else if (Same(here, back)) { Step(); File.Delete(here); }
            }
            foreach (var m in journal.Out)
            {
                string here = Path.Combine(game, m.Target), from = Path.Combine(launcher, m.Store);
                if (!File.Exists(from)) continue;
                if (File.Exists(here))
                {
                    if (Same(here, from)) { Step(); File.Delete(from); continue; }
                    SetAside(launcher, here);
                }
                Move(from, here);
            }
            Step();
            Builds.SetActive(launcher, journal.Project, journal.Game, journal.FromId);
            Finish(launcher, game, journal);
        }

        private static void Finish(string launcher, string game, SwapJournal journal)
        {
            foreach (var m in journal.In.Concat(journal.Out))
            {
                // Папки может ещё не быть: File.Delete тогда ошибается, и журнал остался бы навсегда.
                foreach (var half in new[] { Path.Combine(game, m.Target) + Moving, Path.Combine(launcher, m.Store) + Moving }) if (File.Exists(half)) File.Delete(half);
            }
            Step();
            File.Delete(JournalPath(launcher));
            foreach (var folder in journal.Out.Concat(journal.In).Select(m => Path.GetDirectoryName(m.Target)).Distinct(StringComparer.OrdinalIgnoreCase)) GameReset.RemoveEmpty(game, folder);
            try { Tidy(launcher); }
            catch (IOException) { } // уберётся в следующий раз
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Переносит файл так, чтобы на новом месте никогда не оказалось его половины.</summary>
        private static void Move(string from, string to)
        {
            Step();
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.SetAttributes(from, FileAttributes.Normal);
            if (SameDrive(from, to)) { File.Move(from, to); return; }
            File.Delete(to + Moving);
            File.Copy(from, to + Moving);
            using (var f = new FileStream(to + Moving, FileMode.Open, FileAccess.Write)) f.Flush(true);
            File.SetLastWriteTimeUtc(to + Moving, File.GetLastWriteTimeUtc(from));
            Step();
            File.Move(to + Moving, to);
            Step();
            File.Delete(from);
        }

        private static bool Same(string a, string b)
        {
            FileInfo x = new FileInfo(a), y = new FileInfo(b);
            return x.Length == y.Length && FileCheck.Md5(a) == FileCheck.Md5(b);
        }

        /// <summary>Непонятный файл или папку не удаляет, а переносит в replaced рядом с лаунчером.</summary>
        private static void SetAside(string launcher, string path)
        {
            var folder = Path.Combine(launcher, GameUpdate.BackupFolder, "switch-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var free = folder;
            for (var i = 2; Directory.Exists(free); i++) free = folder + "-" + i;
            var to = Path.Combine(free, Path.GetFileName(path));
            if (Directory.Exists(path)) { Directory.CreateDirectory(free); Directory.Move(path, to); }
            else Move(path, to);
        }

        /// <summary>Раскладывает то, что осталось в builds\switch: официальные файлы пригодятся ещё раз.</summary>
        internal static void Tidy(string launcher)
        {
            if (IsPending(launcher) || !Directory.Exists(Temp(launcher))) return;
            Directory.CreateDirectory(Pool(launcher));
            foreach (var path in Directory.GetFiles(Temp(launcher), "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(path);
                if (name.EndsWith(Moving, StringComparison.Ordinal)) { File.Delete(path); continue; }
                var to = Path.Combine(Pool(launcher), name.Substring(name.IndexOf('-') + 1));
                if (File.Exists(to)) File.Delete(path); else File.Move(path, to);
            }
            Directory.Delete(Temp(launcher), true);
        }

        /// <summary>Удаляет официальные файлы прошлых версий игры: в списке их больше нет, и понадобиться они не могут.</summary>
        public static void DropOutdated(string launcher, IEnumerable<GameFile> files)
        {
            if (IsPending(launcher) || !Directory.Exists(Pool(launcher))) return;
            var now = new HashSet<string>(files.Select(f => f.Hash.ToLowerInvariant()));
            foreach (var path in Directory.GetFiles(Pool(launcher)))
                if (Path.GetFileName(path).Length == 32 && !now.Contains(Path.GetFileName(path))) File.Delete(path);
        }

        // ---------- Новая сборка из нынешней ----------

        /// <summary>
        /// Новая сборка с теми же модами. Игра не меняется: она становится новой сборкой, а прежняя получает копию отличий.
        /// </summary>
        public static void Branch(string launcher, SwapPlan plan, Action<long> progress)
        {
            var part = Home(launcher, plan.From.Id) + Builds.Unfinished;
            var copy = new Builds.CopyPlan { Source = plan.Game };
            copy.Files.AddRange(plan.Own);
            foreach (var t in plan.Own)
            {
                copy.Size += new FileInfo(Path.Combine(plan.Game, t)).Length;
                for (var d = Path.GetDirectoryName(t); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d)) if (!copy.Folders.Contains(d, StringComparer.OrdinalIgnoreCase)) copy.Folders.Add(d);
            }
            var free = PcCheck.FreeSpace(launcher);
            if (free >= 0 && free < copy.Size + 200000000) throw new IOException(L.T("на диске лаунчера не хватает места, нужно {0}", Share.SizeText(copy.Size + 200000000)));
            Builds.Discard(part);
            Builds.Copy(copy, part, progress);
            var store = FilesOf(launcher, plan.From.Id);
            if (Stored(launcher, plan.From.Id).Count > 0) SetAside(launcher, store);
            else if (Directory.Exists(store)) Directory.Delete(store, true);
            WriteContent(launcher, plan.From.Id, plan.Content);
            Directory.Move(part, store);
            Builds.SetActive(launcher, plan.Project.Id, Portable.ToSaved(plan.Game, launcher), plan.To.Id);
        }
    }
}
