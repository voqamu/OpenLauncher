// Проверки лёгких сборок: файлы меняются местами в самой игре, поэтому главное здесь прерывание на каждом шаге.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenLauncher;

static partial class Tests
{
    /// <summary>«Компьютер выключился»: дальше не выполняется ничего, даже возврат файлов.</summary>
    sealed class PowerCut : Exception { }

    sealed class SwapWorld
    {
        public string Home, Game;
        public Project Project = OpenLauncher.Project.All[0];
        public List<GameFile> Files;
        public HashSet<string> Official;
        public Dictionary<string, string> Known = new Dictionary<string, string>();
        public GameBuild A, B;

        public SwapPlan Prepare(GameBuild from, GameBuild to, bool fresh = true)
        {
            var plan = Swap.Prepare(Home, Project, Game, from, to, Files, Official, Known, fresh);
            // «Скачиваем» недостающее: содержимое официального файла известно по имени.
            var stage = Path.Combine(Home, "stage"); Directory.CreateDirectory(stage);
            foreach (var f in plan.Missing) File.WriteAllText(Path.Combine(stage, f.Hash.ToLowerInvariant()), OfficialText(f.Target));
            Swap.Keep(Home, stage, plan.Missing);
            return plan;
        }
        public void Go(GameBuild from, GameBuild to) { Swap.Run(Home, Prepare(from, to)); }
    }

    static string OfficialText(string target) { return target == "copy.dll" || target == "samp.dll" ? "одинаковые" : "официальный " + target; }

    static readonly string[] OfficialNames = { "gta_sa.exe", "samp.dll", "copy.dll", "x.asi", "gone.asi", "mouse.png", "RealSkybox.SA.ini", "crash.cfg", @"models\gta3.img", @"models\hud.txd", @"data\timecyc.dat", @"cleo\a.cleo" };

    static SwapWorld NewWorld(string dir)
    {
        var w = new SwapWorld { Home = Path.Combine(dir, "l"), Game = Path.Combine(dir, @"g\arizona") };
        Directory.CreateDirectory(w.Home);
        w.Files = OfficialNames.Select(n => new GameFile { Target = n, Type = n == "mouse.png" || n == "RealSkybox.SA.ini" ? "res" : "file", Hash = Hash(OfficialText(n)), Size = Encoding.UTF8.GetByteCount(OfficialText(n)), Date = 1600000000 }).ToList();
        w.Official = new HashSet<string>(OfficialNames, StringComparer.OrdinalIgnoreCase);
        foreach (var n in OfficialNames) { Put(w.Game, n, OfficialText(n)); File.SetLastWriteTimeUtc(Path.Combine(w.Game, n), new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(1600000000)); }
        // Сборка А: мод на текстуры, правки настроек, выключенный и удалённый плагины, скрипты.
        foreach (var f in new[] { "gta_sa.exe", @"models\gta3.img", "crash.cfg", "RealSkybox.SA.ini" }) File.WriteAllText(Path.Combine(w.Game, f), "А " + f);
        File.Move(Path.Combine(w.Game, "x.asi"), Path.Combine(w.Game, "x.asi.disabled"));
        File.Delete(Path.Combine(w.Game, "gone.asi")); w.Known["gone.asi"] = "1|1|x";
        foreach (var f in new[] { "MoonLoader.asi", @"moonloader\a.lua", @"moonloader\config\a.ini", @"moonloader\lib\deep\x.lua" }) Put(w.Game, f, "А " + f);
        Put(w.Game, @"moonloader\общий.lua", "одинаковый в обеих");
        File.SetAttributes(Path.Combine(w.Game, @"moonloader\a.lua"), FileAttributes.ReadOnly);
        Put(w.Game, "sa-mp-001.png", "снимок"); Put(w.Game, "!GAMELOG.txt", "журнал"); Put(w.Game, @"moonloader\moonloader.log", "журнал скриптов");

        var saved = Portable.ToSaved(w.Game, w.Home);
        w.A = new GameBuild { Project = "arizona", Name = "Первая", Folder = saved, Id = "arizona-mods-1", Active = true };
        w.B = new GameBuild { Project = "arizona", Name = "Вторая", Folder = saved, Id = "arizona-mods-2" };
        // Сборка Б пришла от друга.
        foreach (var f in new[] { @"models\gta3.img", @"models\hud.txd", "d3d9.dll", @"moonloader\b.lua", "MoonLoader.asi" }) Put(Swap.FilesOf(w.Home, w.B.Id), f, "Б " + f);
        Put(Swap.FilesOf(w.Home, w.B.Id), @"moonloader\общий.lua", "одинаковый в обеих");
        Builds.Save(w.Home, w.Project, new List<GameBuild> { w.A, w.B });
        return w;
    }

    /// <summary>Что видит игра: имена и содержимое.</summary>
    static string See(string game) { return string.Join("\n", Directory.GetFiles(game, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Select(f => f.Substring(game.Length + 1) + "=" + File.ReadAllText(f))); }

    static void SwapBuilds(string dir)
    {
        var w = NewWorld(Path.Combine(dir, "обмен"));
        var first = See(w.Game);
        w.Go(w.A, w.B);
        Func<string, string> read = f => File.Exists(Path.Combine(w.Game, f)) ? File.ReadAllText(Path.Combine(w.Game, f)) : null;
        Check("обмен: новая сборка в игре", read(@"models\gta3.img") == @"Б models\gta3.img" && read("d3d9.dll") == "Б d3d9.dll" && read(@"moonloader\b.lua") != null && read("MoonLoader.asi") == "Б MoonLoader.asi");
        Check("обмен: чужого от прежней не осталось", read(@"moonloader\a.lua") == null && read(@"moonloader\config\a.ini") == null && !Directory.Exists(Path.Combine(w.Game, @"moonloader\lib")) && read("x.asi.disabled") == null);
        Check("обмен: официальные файлы вернулись", new[] { "gta_sa.exe", "crash.cfg", "RealSkybox.SA.ini", "x.asi", "gone.asi" }.All(f => read(f) == OfficialText(f)));
        Check("обмен: журналы и снимки общие", read("sa-mp-001.png") == "снимок" && read("!GAMELOG.txt") == "журнал" && read(@"moonloader\moonloader.log") == "журнал скриптов");
        Check("обмен: выбранная сборка записана, журнала нет", Builds.ActiveId(w.Home, w.A.Folder) == w.B.Id && !Swap.IsPending(w.Home));

        // Игрок и игра меняют файлы, пока стоит вторая сборка.
        File.WriteAllText(Path.Combine(w.Game, @"moonloader\b.lua"), "изменён игроком"); Put(w.Game, @"moonloader\config\b.ini", "записал скрипт"); File.WriteAllText(Path.Combine(w.Game, "crash.cfg"), "записала игра"); File.Delete(Path.Combine(w.Game, "d3d9.dll")); File.WriteAllText(Path.Combine(w.Game, @"data\timecyc.dat"), "новое небо");
        var second = See(w.Game);
        w.Go(w.B, w.A);
        Check("обмен: первая вернулась точно такой же", See(w.Game) == first, See(w.Game));
        w.Go(w.A, w.B);
        Check("обмен: изменения остались в своей сборке", See(w.Game) == second, See(w.Game));
        Check("обмен: второй раз скачивать нечего", Swap.Prepare(w.Home, w.Project, w.Game, w.B, w.A, w.Files, w.Official, w.Known, true).Missing.Count == 0);

        // Без интернета: прежние моды узнаются, а неизвестное изменение останавливает.
        Check("обмен без интернета: новое изменение не угадывается", Error(() => w.Prepare(w.B, w.A, false)) == "" ? File.ReadAllText(Path.Combine(w.Game, @"models\gta3.img")) == @"Б models\gta3.img" : true);
        w.Go(w.B, w.A);
        Check("обмен без интернета: прежние моды узнаются", Error(() => w.Prepare(w.A, w.B, false)) == "", Error(() => w.Prepare(w.A, w.B, false)));
        File.WriteAllText(Path.Combine(w.Game, "samp.dll"), "может быть, обновление");
        Check("обмен без интернета: неизвестный файл останавливает замену", Error(() => w.Prepare(w.A, w.B, false)).Length > 0 && See(w.Game).Contains("может быть, обновление"));
        File.WriteAllText(Path.Combine(w.Game, "samp.dll"), OfficialText("samp.dll"));

        // Обновление игры: устаревший официальный файл не считается модом.
        w.Go(w.A, w.B);
        var newer = w.Files.Select(f => f.Target == @"cleo\a.cleo" ? new GameFile { Target = f.Target, Type = f.Type, Hash = Hash("новее"), Size = Encoding.UTF8.GetByteCount("новее"), Date = 1700000000 } : f).ToList();
        SwapContent c; Dictionary<string, GameFile> b;
        var own = Swap.Differences(w.Home, w.Game, newer, w.Official, w.Known, out c, out b);
        Check("обмен: устаревший файл игры не мод", !own.Contains(@"cleo\a.cleo") && own.Contains(@"models\gta3.img"), string.Join(",", own));

        // Список сборок потеряли, а сами они целы.
        w.Go(w.B, w.A);
        Check("обмен: лаунчер внутри игры отклонён", Throws(() => Swap.Differences(Path.Combine(w.Game, "l"), w.Game, w.Files, w.Official, w.Known, out c, out b)));
    }

    /// <param name="copy">Игра и лаунчер на разных дисках: файлы копируются, а не переезжают.</param>
    /// <param name="kind">1: выключение на каждом шаге, 2: дважды, 3: ошибка на каждом шаге. Части долгие и идут отдельно.</param>
    static void SwapInterrupted(string dir, bool copy, int kind)
    {
        var name = copy ? "разные диски" : "один диск";
        Launch.Running = () => false;
        Swap.AlwaysCopy = copy;
        try
        {
            var sample = NewWorld(Path.Combine(dir, "образец")); var samplePlan = sample.Prepare(sample.A, sample.B); var first = See(sample.Game);
            var steps = 0; Swap.Step = () => steps++; Swap.Run(sample.Home, samplePlan); Swap.Step = () => { };
            var second = See(sample.Game);
            if (kind == 1)
            {
            // 1. Выключение перед каждым действием, потом обычный запуск лаунчера.
            int cuts = 0, started = 0; var bad = new List<string>();
            for (var n = 1; ; n++)
            {
                var w = NewWorld(Path.Combine(dir, "cut" + copy + n));
                var plan = w.Prepare(w.A, w.B);
                if (!Cut(n, () => Swap.Forward(w.Home, Swap.Begin(w.Home, plan)))) break;
                cuts++;
                var pending = Swap.IsPending(w.Home);
                if (pending) started++;
                Swap.Recover(w.Home);
                if (See(w.Game) != (pending || Builds.ActiveId(w.Home, w.A.Folder) == w.B.Id ? second : first)) bad.Add(n + ": после выключения");
                if (Swap.IsPending(w.Home)) bad.Add(n + ": журнал остался");
                var now = Builds.ActiveId(w.Home, w.A.Folder) == w.B.Id;
                if (now) w.Go(w.B, w.A);
                if (See(w.Game) != first) bad.Add(n + ": первая сборка не та");
                w.Go(w.A, w.B);
                if (See(w.Game) != second) bad.Add(n + ": вторая сборка не та");
                Directory.Delete(Path.GetDirectoryName(w.Home), true);
            }
            Check("прерывание, " + name + ": выключений " + cuts + ", из них посреди замены " + started, bad.Count == 0 && started > 20, string.Join("; ", bad.Take(5)));
                Check("прерывание проверено на каждом шаге, " + name, cuts == steps, cuts + " " + steps);
            }
            else if (kind == 2)
            {
            // 2. Второе выключение, пока лаунчер доделывает первое.
            var bad = new List<string>(); var twice = 0;
            for (var n = 3; n <= steps; n += 4)
                for (var m = 1; ; m += 3)
                {
                    var w = NewWorld(Path.Combine(dir, "twice" + copy + n + "-" + m)); var plan = w.Prepare(w.A, w.B);
                    Cut(n, () => Swap.Forward(w.Home, Swap.Begin(w.Home, plan)));
                    var again = Swap.IsPending(w.Home) && Cut(m, () => Swap.Recover(w.Home));
                    var expect = Swap.IsPending(w.Home) || Builds.ActiveId(w.Home, w.A.Folder) == w.B.Id ? second : first;
                    Swap.Recover(w.Home);
                    if (See(w.Game) != expect || Swap.IsPending(w.Home)) bad.Add(n + "+" + m);
                    if (expect == second) { w.Go(w.B, w.A); if (See(w.Game) != first) bad.Add(n + "+" + m + ": первая не та"); }
                    Directory.Delete(Path.GetDirectoryName(w.Home), true);
                    if (!again) break;
                    twice++;
                }
            Check("прерывание дважды, " + name + ": случаев " + twice, bad.Count == 0 && twice > 20, string.Join("; ", bad.Take(5)));
            }
            else
            {
            // 3. Ошибка на каждом шаге: всё возвращается сразу. И выключение посреди возврата.
            var bad = new List<string>(); int failures = 0, back = 0;
            for (var n = 1; n <= steps; n++)
                for (var m = 0; ; m += 4)
                {
                    var w = NewWorld(Path.Combine(dir, "fail" + copy + n + "-" + m)); var plan = w.Prepare(w.A, w.B);
                    var step = 0; var cut = false; var thrown = false;
                    Swap.Step = () => { step++; if (step == n) throw new IOException("диск"); if (m > 0 && step == n + m) { cut = true; throw new PowerCut(); } };
                    try { Swap.Run(w.Home, plan); } catch (Exception) { thrown = true; }
                    Swap.Step = () => { };
                    failures++; if (cut) back++;
                    if (cut) Swap.Recover(w.Home);
                    var active = Builds.ActiveId(w.Home, w.A.Folder);
                    if (!thrown || Swap.IsPending(w.Home) || See(w.Game) != first || active != w.A.Id) { bad.Add(n + "+" + m + (Swap.IsPending(w.Home) ? " журнал" : active != w.A.Id ? " отметка" : " файлы")); break; }
                    w.Go(w.A, w.B);
                    if (See(w.Game) != second) bad.Add(n + "+" + m + ": вторая не та");
                    Directory.Delete(Path.GetDirectoryName(w.Home), true);
                    if (m > 0 && !cut) break;
                    if (n % 5 != 0) break; // выключение посреди возврата проверяется на каждом пятом
                }
            Check("ошибка на каждом шаге, " + name + ": случаев " + failures + ", с выключением " + back, bad.Count == 0 && back > 5, string.Join("; ", bad.Take(5)));
            }
        }
        finally { Swap.AlwaysCopy = false; Swap.Step = () => { }; Launch.Running = null; }
    }

    static void SwapRefused(string dir)
    {
        Launch.Running = () => false;
        // Файл занят другой программой: замена отменяется, ничего не теряется.
        var busy = NewWorld(Path.Combine(dir, "занят")); var before = See(busy.Game); var busyPlan = busy.Prepare(busy.A, busy.B);
        using (new FileStream(Path.Combine(busy.Game, @"moonloader\lib\deep\x.lua"), FileMode.Open, FileAccess.Read, FileShare.Read)) Check("обмен: занятый файл отменяет замену", Throws(() => Swap.Run(busy.Home, busyPlan)) && !Swap.IsPending(busy.Home));
        Check("обмен: после отмены всё как было", See(busy.Game) == before);

        // Пока замена не закончена, игра не запускается.
        var half = NewWorld(Path.Combine(dir, "половина")); var halfPlan = half.Prepare(half.A, half.B);
        Cut(12, () => Swap.Forward(half.Home, Swap.Begin(half.Home, halfPlan)));
        Check("обмен: игра с половиной файлов не запустится", Swap.IsPending(half.Home) && Error(() => GameStart.Prepare(half.Project, Phoenix, new Settings { Nick = "Test_Player" }, half.Game, half.Home, null, null, t => true)).Length > 0);
        File.WriteAllText(Path.Combine(half.Home, Swap.JournalName), File.ReadAllText(Path.Combine(half.Home, Swap.JournalName)).Replace(@"builds\\", @"..\\..\\"));
        var was = See(half.Game);
        Check("обмен: журнал с чужими путями не выполняется", Throws(() => Swap.Recover(half.Home)) && See(half.Game) == was);
        Launch.Running = null;
    }

    /// <returns>false, если до этого шага дело не дошло.</returns>
    static bool Cut(int step, Action action)
    {
        var n = 0;
        Swap.Step = () => { if (++n == step) throw new PowerCut(); };
        try { action(); return false; }
        catch (PowerCut) { return true; }
        finally { Swap.Step = () => { }; }
    }

    static void SwapBranch(string dir)
    {
        var w = NewWorld(Path.Combine(dir, "ветка"));
        var c = new GameBuild { Project = "arizona", Name = "Копия", Folder = w.A.Folder, Id = "arizona-mods-3" };
        Builds.Save(w.Home, w.Project, new List<GameBuild> { w.A, w.B, c });
        ScriptSets.Attach(w.Home, w.Game, w.A.Id, null);
        ScriptSets.Update(w.Home, w.Game, g => g.Sets.Add(new ScriptSet { Name = "Капт", Files = new List<string> { "a.lua" } }));
        ScriptSets.Attach(w.Home, w.Game, w.A.Id, c.Id);
        var first = See(w.Game);
        Swap.Branch(w.Home, w.Prepare(w.A, c), n => { });
        Check("сборка с теми же модами: игра не изменилась, выбрана новая", See(w.Game) == first && Builds.ActiveId(w.Home, w.A.Folder) == c.Id);
        Check("наборы скриптов: у копии такие же", ScriptSets.Load(w.Home, w.Game).Sets.Single().Name == "Капт");
        ScriptSets.Update(w.Home, w.Game, g => g.Sets.Clear());
        File.WriteAllText(Path.Combine(w.Game, @"moonloader\config\a.ini"), "правка в копии"); File.Delete(Path.Combine(w.Game, "MoonLoader.asi"));
        var changed = See(w.Game);
        w.Go(c, w.A);
        Check("сборка с теми же модами: прежняя не изменилась", See(w.Game) == first, See(w.Game));
        Check("наборы скриптов: у прежней остались свои", ScriptSets.Load(w.Home, w.Game).Sets.Single().Files.Single() == "a.lua");
        w.Go(w.A, c);
        Check("сборка с теми же модами: правки в копии на месте", See(w.Game) == changed);
        w.Go(c, w.B); w.Go(w.B, w.A);
        Check("три сборки по кругу", See(w.Game) == first);

        // Создание прервали: первая сборка стоит в игре, а в её папке остались лишние копии.
        Put(Swap.FilesOf(w.Home, w.A.Id), "MoonLoader.asi", "остаток");
        w.Go(w.A, w.B); w.Go(w.B, w.A);
        Check("остатки прерванного создания не портят сборку", See(w.Game) == first && Directory.GetFiles(Path.Combine(w.Home, GameUpdate.BackupFolder), "MoonLoader.asi", SearchOption.AllDirectories).Length == 1);

        File.Delete(Path.Combine(w.Home, Builds.FileName));
        Builds.SetActive(w.Home, "arizona", w.A.Folder, w.A.Id);
        Check("пропавший список сборок восстанавливает выбранную", Builds.ActiveId(w.Home, w.A.Folder) == w.A.Id && Builds.List(w.Home, w.Project, w.Game).Count == 1);
    }
}
