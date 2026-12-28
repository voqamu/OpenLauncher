// Проверки логики. Настоящая игра не запускается: вместо неё работает заглушка FakeGame.cs.
using System;
using Microsoft.Win32;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using OpenLauncher;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]

static partial class Tests
{
    static int failed, passed;

    static void Check(string name, bool ok, string details = "")
    {
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name + (ok ? "" : "  " + details));
    }

    static bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }

    static int Main(string[] argv)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var dir = Path.Combine(Path.GetTempPath(), "open launcher тест " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Части не зависят друг от друга, их можно запускать одновременно: Tests.exe --part 1. Все запуски заглушки игры в первой части.
            var parts = new Action[][]
            {
                new Action[] { () => SystemLibraries(dir), // первой: дальше все запуски игры идут уже с этой защитой
                    () => StartAndShortcut(dir), () => Dlls(dir), () => PortableMode(dir), () => StartFromShortcut(dir), () => GameEnds(dir), () => Casing(dir) },
                new Action[] { Arguments, Servers, Bonuses, () => SettingsFile(dir), () => Files(dir), () => Scripts(dir), () => SetsOfScripts(dir), () => OldAndNewGraphics(dir), () => ModernCorePlugin(dir) },
                new Action[] { () => BigDownload(dir), () => MoonLoaderSetup(dir), () => ScriptLibraries(dir), () => KnownLibraries(dir), () => ProjectModSet(dir), () => ScriptDirectives(dir), Pings, () => OwnArguments(dir), Colors, Questions, OldParticles, CrashKinds, () => CrashReasons(dir), () => WithoutScripts(dir), () => OwnCrashLog(dir), Reports },
                new Action[] { () => ListOfBuilds(dir), () => CopyOfBuild(dir), ShareRules, () => Sharing(dir), ColoursFromSettings, () => SharingLook(dir), () => SecretsInScripts(dir), () => PcChecks(dir), Languages },
                new Action[] { () => LauncherUpdate(dir) }, // эти три самые долгие, поэтому идут отдельно
                new Action[] { () => GameUpdating(dir) },
                new Action[] { () => FullCheckAndReset(dir) },
                new Action[] { () => SwapBuilds(dir), () => SwapBranch(dir), () => SwapRefused(dir) },
                new Action[] { () => SwapInterrupted(dir, false, 1) }, new Action[] { () => SwapInterrupted(dir, false, 2) }, new Action[] { () => SwapInterrupted(dir, false, 3) },
                new Action[] { () => SwapInterrupted(dir, true, 1) }, new Action[] { () => SwapInterrupted(dir, true, 2) }, new Action[] { () => SwapInterrupted(dir, true, 3) }
            };
            var part = Array.IndexOf(argv, "--part");
            foreach (var test in part < 0 ? parts.SelectMany(p => p) : parts[int.Parse(argv[part + 1]) - 1]) test();
            if (argv.Contains("--live")) Live();
        }
        finally { Directory.Delete(dir, true); }
        Console.WriteLine("\nПройдено: " + passed + ", ошибок: " + failed);
        return failed == 0 ? 0 : 1;
    }

    static readonly Server Phoenix = new Server { Number = 1, Name = "Phoenix", Host = "phoenix.arizona-rp.com", Port = 7777 };

    static void Arguments()
    {
        var s = new Settings { Nick = "Test_Player" };
        var a = Launch.BuildArguments(Project.ById("arizona"), Phoenix, s);
        Check("параметры по умолчанию", a == "-c -h phoenix.arizona-rp.com -p 7777 -n Test_Player -mem 2048 -window -widescreen -modern_scale -arizona -cdn 0,0,0", a);
        s.Options["-widescreen"] = false; s.Options["-enable_grass"] = true; s.Memory = 4096;
        a = Launch.BuildArguments(Project.ById("rodina"), Phoenix, s);
        Check("переключатели и Rodina", a == "-c -h phoenix.arizona-rp.com -p 7777 -n Test_Player -mem 4096 -window -modern_scale -enable_grass -rodina -cdn 0,0,0", a);

        s = new Settings { Nick = "Test_Player" };
        foreach (var o in GameOption.All) s.Options[o.Flag] = false;
        foreach (var f in new[] { "-old_window", "-offcef", "-show_dialog_ids", "-use_d3dx9_43" })
        {
            Check("есть настройка " + f + ", по умолчанию выключена", GameOption.All.Single(o => o.Flag == f).Default == false);
            s.Options[f] = true;
        }
        s.ReserveCdn[0] = true; s.ReserveCdn[2] = true;
        a = Launch.BuildArguments(Project.ById("arizona"), Phoenix, s);
        Check("новые параметры и CDN", a == "-c -h phoenix.arizona-rp.com -p 7777 -n Test_Player -mem 2048 -window -old_window -offcef -show_dialog_ids -use_d3dx9_43 -arizona -cdn 1,0,1", a);
        Check("нет повторяющихся параметров", GameOption.All.Select(o => o.Flag).Distinct().Count() == GameOption.All.Length);

        s = new Settings { Nick = "Test_Player", Memory = 0, OmitCdn = true };
        a = Launch.BuildArguments(Project.ById("arizona"), Phoenix, s);
        Check("память и CDN не заданы", a == "-c -h phoenix.arizona-rp.com -p 7777 -n Test_Player -window -widescreen -modern_scale -arizona", a);

        foreach (var good in new[] { "abc", "Ivan_Ivanov", "A1234567890123456789" }) Check("ник подходит: " + good, Launch.IsValidNick(good));
        foreach (var bad in new[] { null, "", "ab", "A12345678901234567890", "Иван_Иванов", "a b c", "abc -x", "abc\"", "abc\n" })
            Check("ник отклонён: " + (bad ?? "null").Replace("\n", "\\n"), !Launch.IsValidNick(bad));
        Check("плохой ник не попадает в команду", Throws(() => Launch.BuildArguments(Project.All[0], Phoenix, new Settings { Nick = "x -y" })));
        Check("плохой адрес не попадает в команду", Throws(() => Launch.BuildArguments(Project.All[0], new Server { Host = "a.com -x", Port = 1 }, new Settings { Nick = "Test" })));
    }

    static void Servers()
    {
        var l = ServerList.Parse("{\"query\":[" +
            "{\"number\":2,\"name\":\"Южный\",\"ip\":\"b.example.com\",\"port\":8904,\"online\":5,\"maxplayers\":10,\"queue\":3}," +
            "{\"number\":1,\"name\":\"One\",\"ip\":\"1.2.3.4\",\"port\":7777}," +
            "{\"number\":3,\"name\":\"Evil\",\"ip\":\"x.com -n hacker\",\"port\":7777}," +
            "{\"number\":4,\"name\":\"Flag\",\"ip\":\"-evil\",\"port\":7777}," +
            "{\"number\":5,\"name\":\"BadPort\",\"ip\":\"x.com\",\"port\":70000}, 17, null]}");
        Check("подозрительные серверы пропущены", l.Count == 2, l.Count.ToString());
        Check("сортировка и поля", l[0].Name == "One" && l[1].Name == "Южный" && l[1].Port == 8904 && l[1].QueueText == "очередь 3" && l[0].QueueText == "");
        Func<int, int, Server> full = (online, queue) => new Server { Number = 7, Name = "Mesa", Online = online, MaxPlayers = 1000, Queue = queue, Experience = 2 };
        Check("метка сервера", full(500, 0).MarkText == "" && full(949, 0).MarkText == "" && full(968, 0).MarkText == "осталось 32" && full(1000, 0).MarkText == "мест нет" && full(1000, 97).MarkText == "очередь 97");
        Check("свободные места в шапке", full(794, 0).FreeText == "Свободно мест: 206" && full(1000, 97).FreeText == "Очередь 97" && full(968, 0).FreeText == "Осталось мест: 32");
        Check("опыт рядом с очередью короче", full(500, 0).BonusWord == "опыт" && full(1000, 97).BonusMark == "x2" && full(1000, 97).BonusWord == "");
        Check("сервер без мест не помечен", new Server { Name = "x" }.MarkText == "");
        Check("чужой формат даёт понятную ошибку", Throws(() => ServerList.Parse("[]")) && Throws(() => ServerList.Parse("<html>")));
    }

    static void Bonuses()
    {
        Func<string, string> server = more => "{\"number\":1,\"name\":\"One\",\"ip\":\"1.2.3.4\",\"port\":7777" + more + "}";
        Func<string, string> text = value => ServerList.Parse("{\"arizona\":[" + server(",\"experienceMultiplier\":" + value) + "]}", "arizona")[0].BonusText;
        Check("акция на опыт видна", text("2") == "x2 опыт" && text("4") == "x4 опыт" && text("1.5") == "x1.5 опыт", text("1.5"));
        foreach (var none in new[] { "0", "1", "-4", "1000", "null", "\"4\"", "true" }) Check("не акция: " + none, text(none) == "");

        var both = "{\"rodina\":[" + server("") + "],\"arizona\":[" + server(",\"experienceMultiplier\":4") + "]}";
        Check("у каждого проекта свой раздел", ServerList.Parse(both, "arizona")[0].BonusText == "x4 опыт" && ServerList.Parse(both, "rodina")[0].BonusText == "");

        var arizona = Project.ById("arizona");
        var old = "{\"query\":[" + server("") + "]}";
        var asked = new List<string>();
        Func<string, string> load = first => ServerList.LoadAsync(arizona, url =>
        {
            asked.Add(url);
            if (url == arizona.ServersUrl) return System.Threading.Tasks.Task.FromResult(old);
            if (first == null) throw new IOException("нет связи");
            return System.Threading.Tasks.Task.FromResult(first);
        }).Result;
        Check("общий список берётся первым", load(both) == both);
        foreach (var bad in new[] { null, "<html>", "{}", "{\"arizona\":[]}" }) Check("запасной список вместо: " + (bad ?? "ошибки связи"), load(bad) == old);
        asked.Clear(); load(null); Check("порядок адресов: основной, запасной, список проекта", asked.SequenceEqual(new[] { Project.AllServersUrl, Project.ReserveServersUrl, arizona.ServersUrl }));
        foreach (var how in new[] { "ошибка", "мусор", "молчит" })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var got = ServerList.LoadAsync(arizona, url =>
            {
                if (url == Project.ReserveServersUrl) return System.Threading.Tasks.Task.FromResult(both);
                if (how == "ошибка") throw new IOException("нет связи");
                return how == "мусор" ? System.Threading.Tasks.Task.FromResult("<html>") : new System.Threading.Tasks.TaskCompletionSource<string>().Task;
            }, 200).Result;
            Check("запасной адрес, если основной: " + how, got == both && watch.Elapsed.TotalSeconds < 5);
        }
        var day = new DateTime(2026, 12, 28, 18, 5, 0);
        Check("пометка об устаревшем онлайне", ServerList.StaleText(day, day.AddHours(1)) == "Онлайн устарел, список от 18:05" && ServerList.StaleText(day, day.AddDays(1)) == "Онлайн устарел, список от 28.12 в 18:05", ServerList.StaleText(day, day.AddDays(1)));
        Check("запасной список читается", ServerList.Parse(old, "arizona").Count == 1);

        Func<int, int, string> at = (m, s) => PayDay.Text(arizona, new DateTime(2026, 12, 27, 14, m, s, DateTimeKind.Utc));
        Check("время до PayDay", at(0, 0) == "PayDay через 30 мин" && at(29, 59) == "PayDay через 1 мин" && at(30, 0) == "PayDay через 30 мин" && at(48, 30) == "PayDay через 12 мин" && at(59, 59) == "PayDay через 1 мин", at(48, 30));
        Check("для Rodina время PayDay не показывается", PayDay.Text(Project.ById("rodina"), DateTime.UtcNow) == "");
    }

    /// <summary>Текст читается в любой палитре, в любой час и на любом сервере.</summary>
    static void Colors()
    {
        var bad = new Dictionary<string, string>();
        var count = 0;
        Action<string, Rgb, Rgb, double, string> add = (name, a, b, least, at) =>
        {
            count++;
            var c = Rgb.Contrast(a, b);
            if (c < least && !bad.ContainsKey(name)) bad[name] = name + " " + at + " " + c.ToString("0.00");
        };
        var white = Rgb.Parse("#FFFFFF");
        var near = "";
        foreach (var light in new[] { false, true })
            foreach (var palette in Palettes.All)
                foreach (var rodina in new[] { false, true })
                    for (var i = 0; i <= 200; i++)
                    {
                        // Номер, час, загрузка и свой цвет меняются вразнобой, чтобы встретились разные сочетания.
                        var server = new Server { Number = i % 60 + 1, Online = i * 5, MaxPlayers = 1000 };
                        var look = Palettes.Compute(palette, light, i * .12, Palettes.Accents[i % 5], server, rodina);
                        var at = palette + (light ? " светлая " : " тёмная ") + (rodina ? "Rodina " : "Arizona ") + i;
                        foreach (var bg in new[] { look.Bg, look.Raised, look.Control, look.ControlHover, look.Field, look.Popup, look.Selected, look.WarnSoft, look.DangerSoft }) add("текст", look.Ink, bg, 4.5, at);
                        foreach (var bg in new[] { look.Bg, look.Raised, look.Field, look.Popup, look.Selected, look.WarnSoft, look.DangerSoft }) add("пояснения", look.Muted, bg, 4.5, at);
                        foreach (var bg in new[] { look.Bg, look.Raised, look.Selected, look.WarnSoft }) add("предупреждение", look.Warn, bg, 4.5, at);
                        foreach (var bg in new[] { look.Bg, look.Popup, look.DangerSoft }) add("ошибка", look.Danger, bg, 4.5, at);
                        foreach (var bg in new[] { look.Bg, look.Raised, look.Popup, look.Selected }) add("цвет оформления", look.Accent, bg, 4.5, at);
                        add("кнопка", look.OnAccent, look.Accent, 4.5, at); add("кнопка под курсором", look.OnAccent, look.AccentHover, 4.5, at);
                        add("«Играть»", look.OnPlay, look.Play, 4.5, at); add("«Играть» под курсором", look.OnPlay, look.PlayHover, 4.5, at);
                        foreach (var bg in new[] { look.Bg, look.Field, look.Popup }) add("рамка поля", look.Edge, bg, 3, at);
                        add("переключатель", look.SwitchOff, look.Bg, 3, at); add("кружок переключателя", white, look.SwitchOff, 3, at);
                        add("линия онлайна", look.Gauge, look.Bg, 3, at); add("линия полного сервера", look.WarnLine, look.Bg, 3, at); add("линия полного выбранного", look.WarnLine, look.Selected, 3, at);

                        // Шапка: вкладки сверху, крупное название ниже, строка под ним на плато, а без пейзажа на самой шапке.
                        add("вкладки", white, look.Sky0, 4.5, at); add("вкладки", white, look.Sky1, 4.5, at); add("название сервера", white, look.Sky2, 3, at);
                        var ground = look.HasSky ? new[] { look.Mid, look.Mid.Mix(look.Near, .35) } : palette == Palettes.Load ? new[] { look.Sky2, look.Sky3, look.Liquid } : new[] { look.Sky2, look.Sky3, look.Glow1, look.Glow2 };
                        foreach (var bg in ground) add("строка сервера", white, bg, 4.5, at);
                        foreach (var bg in new[] { look.Sky0, look.Sky1, look.Sky2, look.Sky3 }.Concat(ground))
                        {
                            Rgb plate = bg.Mix(Palettes.PlateColor, Palettes.Plate), solid = bg.Mix(Palettes.PlateColor, Palettes.SolidPlate);
                            add("ник", white, plate, 4.5, at); add("край «Играть»", look.Play, plate, 3, at);
                            add("очередь в шапке", Palettes.Mark, solid, 4.5, at); add("ошибка в шапке", Palettes.ErrorMark, solid, 4.5, at);
                        }
                        if (Palettes.Apart(look.Warn.Hue, look.Accent.Hue) < 30) near = at + " " + Palettes.Apart(look.Warn.Hue, look.Accent.Hue).ToString("0");
                    }
        Check("текст читается во всех палитрах, пар проверено: " + count, bad.Count == 0, string.Join("; ", bad.Values));
        Check("предупреждение не сливается с цветом окна", near == "", near);
        var one = Palettes.Compute(Palettes.Horizon, false, 3, null, null); var other = Palettes.Compute(Palettes.Horizon, false, 19, null, null);
        Check("«Горизонт»: небо меняется, окно нет", one.Sky0.R != other.Sky0.R && one.Accent.R == other.Accent.R && one.Bg.G == other.Bg.G);
        Check("небо по часам и на выбор", Palettes.SkyHour(Palettes.Clock, 15.5) == 15.5 && Palettes.SkyHour("???", 4) == 4 && Palettes.SkyHour("day", 2) == 13 && Palettes.Skies.Length == Palettes.SkyTitles.Length && Palettes.All.Length == Palettes.Titles.Length && Palettes.All.Length == Palettes.Hints.Length);
        Check("неизвестная палитра и чужой цвет не ломают окно", Palettes.Compute("???", false, 30, "красный", null).Palette == Palettes.Horizon && !Throws(() => Palettes.Compute(Palettes.Own, true, -5, null, null)));
        Check("сервер без мест не ломает расчёт", Palettes.Fullness(new Server { Online = 5 }) == 0 && Palettes.Fullness(new Server { Online = 50, MaxPlayers = 10 }) == 1);
    }

    static void Questions()
    {
        var q = Question.Parse("Починить игру Arizona?\n\nПапка: D:\\Игры");
        Check("вопрос: заголовок и кнопка", q.Title == "Починить игру Arizona?" && q.Text == "Папка: D:\\Игры" && q.Yes == "Починить" && q.No == "Отмена");
        q = Question.Parse("Уже есть, но отличается: x. Заменить? Прежние файлы уйдут в корзину.");
        Check("вопрос в середине текста", q.Title == "" && q.Text.StartsWith("Уже есть") && q.Yes == "Заменить");
        q = Question.Parse("Игра уже запущена. Запустить ещё одну копию?");
        Check("вопрос в конце текста", q.Title == "" && q.Yes == "Запустить" && q.No == "Отмена");
        q = Question.Parse("Всё верно?");
        Check("вопрос без глагола", q.Yes == "Да" && q.No == "Нет");
    }

    static void SettingsFile(string dir)
    {
        var p = Path.Combine(dir, "settings.json");
        Check("нет файла: значения по умолчанию", Settings.Load(p).Memory == 2048);
        var s = new Settings { Nick = "Test_Player", Memory = 1024 };
        s.Favorites.Add("arizona:14"); s.Options["-x"] = true; s.LastServer["arizona"] = 14; s.GameFolders["arizona"] = @"D:\Игры\Arizona";
        s.ReserveCdn[1] = true;
        s.Save(p); s.Save(p);
        var r = Settings.Load(p);
        Check("сохранение и загрузка", r.Nick == "Test_Player" && r.Memory == 1024 && r.Favorites.Single() == "arizona:14" && r.Options["-x"] && r.LastServer["arizona"] == 14 && r.GameFolders["arizona"] == @"D:\Игры\Arizona");
        Check("CDN сохраняется", r.ReserveCdn.SequenceEqual(new[] { false, true, false }));
        File.WriteAllText(p, "{\"Nick\":\"Old_Player\",\"Options\":{\"-x\":true}}");
        r = Settings.Load(p);
        Check("настройки прошлой версии читаются", r.Nick == "Old_Player" && r.Options["-x"] && r.ReserveCdn.SequenceEqual(new[] { false, false, false }));
        Check("у прошлой версии память и CDN прежние, проверка включена", r.Memory == 2048 && !r.OmitCdn && r.CheckUpdates);
        Check("у прошлой версии палитра по умолчанию", r.Palette == Palettes.Horizon && r.SkyTime == Palettes.Clock && !r.LightLook && r.Animation && r.LookSeen == 0);
        File.WriteAllText(p, "{\"Palette\":\"sky\",\"LookChosen\":false}"); Check("«Небо», которое не выбирали, сменяется «Горизонтом»", Settings.Load(p).Palette == Palettes.Horizon);
        foreach (var kept in new[] { "sky", "server", "load", "own" }) { File.WriteAllText(p, "{\"Palette\":\"" + kept + "\",\"Accent\":\"#4CC38A\",\"LightLook\":true,\"LookChosen\":true}"); var k = Settings.Load(p); Check("выбранная раньше палитра остаётся: " + kept, k.Palette == kept && k.Accent == "#4CC38A" && k.LightLook); }
        new Settings { Palette = Palettes.Sky, SkyTime = "dusk", LookSeen = Settings.LookNow }.Save(p); Check("выбор неба сохраняется", Settings.Load(p).Palette == Palettes.Sky && Settings.Load(p).SkyTime == "dusk");
        File.WriteAllText(p, "{\"SkyTime\":\"полдень\"}"); Check("странное небо исправлено", Settings.Load(p).SkyTime == Palettes.Clock);
        new Settings { Memory = 0, OmitCdn = true, CheckUpdates = false }.Save(p);
        r = Settings.Load(p);
        Check("«не задавать» сохраняется", r.Memory == 0 && r.OmitCdn && !r.CheckUpdates && !r.WithMoonLoader);
        new Settings { SpeedLimit = 25 }.Save(p); Check("лимит скорости сохраняется", Settings.Load(p).SpeedLimit == 25);
        File.WriteAllText(p, "{\"SpeedLimit\":3}"); Check("странный лимит скорости исправлен", Settings.Load(p).SpeedLimit == 0);
        File.WriteAllText(p, "{\"ReserveCdn\":[true]}");
        Check("неполный CDN исправлен", Settings.Load(p).ReserveCdn.Count == 3);
        File.WriteAllText(p, "{\"Memory\":-5,\"Nicks\":null}");
        Check("странные значения исправлены", Settings.Load(p).Memory == 2048 && Settings.Load(p).Nicks != null);
        File.WriteAllText(p, "{сломано");
        Check("испорченный файл не мешает запуску", Settings.Load(p).Memory == 2048 && File.Exists(p + ".bad"));
    }

    static void Files(string dir)
    {
        var g = Path.Combine(dir, "files"); Directory.CreateDirectory(Path.Combine(g, "sub"));
        File.WriteAllText(Path.Combine(g, "same.dll"), "abc");
        File.WriteAllText(Path.Combine(g, "changed.dll"), "abd");
        File.WriteAllText(Path.Combine(g, "user.ini"), "мои настройки");
        File.WriteAllText(Path.Combine(g, "sub", "size.img"), "12345");
        const string abc = "900150983cd24fb0d6963f7d28e17f72";
        var json = "{\"data\":[{\"name\":\"same.dll\",\"size\":3,\"hash\":\"" + abc + "\"},{\"name\":\"changed.dll\",\"size\":3,\"hash\":\"" + abc + "\"}," +
            "{\"name\":\"user.ini\",\"size\":1,\"hash\":\"0\"},{\"name\":\"..\",\"data\":[{\"name\":\"secret.txt\",\"size\":1}]}," +
            "{\"type\":\"dir\",\"name\":\"sub\",\"data\":[{\"name\":\"size.img\",\"size\":9},{\"name\":\"none.img\",\"size\":4294967296}]}]}";
        var r = FileCheck.Compare(json, g);
        Check("отличия найдены", r.Changed.SequenceEqual(new[] { "changed.dll", @"sub\size.img" }), string.Join(",", r.Changed));
        Check("отсутствующие найдены, выход из папки запрещён", r.Missing.SequenceEqual(new[] { @"sub\none.img" }) && r.Checked == 5, string.Join(",", r.Missing) + " " + r.Checked);
        Check("отпечаток постоянный", r.Signature.Length == 32 && FileCheck.Compare(json, g).Signature == r.Signature);
        Check("новое обновление меняет отпечаток", FileCheck.Compare(json.Replace(abc, new string('1', 32)), g).Signature != r.Signature);

        const string variants = "{\"data\":[{\"type\":\"delete\",\"name\":\"old.ide\"}," +
            "{\"type\":\"file\",\"name\":\"trees.img_default\",\"size\":SIZE,\"install_as\":\"trees.img\"}," +
            "{\"type\":\"file\",\"name\":\"trees.img_future\",\"size\":7,\"install_as\":\"trees.img\"}]}";
        r = FileCheck.Compare(variants.Replace("SIZE", "3"), g);
        Check("нет ни одного варианта: отсутствует один файл", r.Missing.SequenceEqual(new[] { "trees.img" }) && r.Changed.Count == 0 && r.Checked == 1);
        File.WriteAllText(Path.Combine(g, "trees.img"), "abc");
        r = FileCheck.Compare(variants.Replace("SIZE", "3"), g);
        Check("подходит любой вариант, удалённые не считаются", r.Ok && r.Signature == "", string.Join(",", r.Missing.Concat(r.Changed)));
        r = FileCheck.Compare(variants.Replace("SIZE", "5"), g);
        Check("не подошёл ни один вариант", r.Changed.SequenceEqual(new[] { "trees.img" }));
    }

    static void StartAndShortcut(string dir)
    {
        var g = Path.Combine(dir, "игра с пробелом"); Directory.CreateDirectory(g);
        var exe = Path.Combine(g, Launch.GameExe);
        Check("без игры папка не подходит", !Launch.HasGame(g) && !Launch.HasGame(null));
        File.Copy(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "FakeGame.exe"), exe);
        Check("игра найдена рядом с лаунчером", Launch.FindGame(Project.All[0], g) == g);

        var args = Launch.BuildArguments(Project.All[0], Phoenix, new Settings { Nick = "Test_Player" });
        Launch.Start(g, args);
        var log = Path.Combine(g, "started.txt");
        for (var i = 0; i < 100 && !File.Exists(log); i++) Thread.Sleep(100);
        Thread.Sleep(200);
        var got = File.Exists(log) ? File.ReadAllLines(log) : new string[] { "", "" };
        Check("игра получила те же параметры", got[0] == args, got[0]);
        Check("игра запущена в своей папке", string.Equals(got[1], g, StringComparison.OrdinalIgnoreCase), got[1]);

        var lnk = Path.Combine(dir, "Родина Южный - Test_Player.lnk");
        Shortcut.Create(lnk, exe, args, g);
        var read = Shortcut.Read(lnk);
        Check("ярлык с русским именем", Path.GetFileName(read[0]) == Launch.GameExe && read[1] == args, read[0] + " | " + read[1]);
    }

    static void Scripts(string dir)
    {
        var f = Path.Combine(dir, "moonloader"); Directory.CreateDirectory(Path.Combine(f, "lib"));
        Check("нет папки moonloader: нет скриптов", Mods.Find(Path.Combine(dir, "нет")).Count == 0);
        File.WriteAllText(Path.Combine(f, "calc.lua"), "script_author('by A')\r\nscript_name('{FF0000}Калькулятор')\r\nscript_version(\"1.2\")", System.Text.Encoding.GetEncoding(1251));
        File.WriteAllText(Path.Combine(f, "utf.lua.disabled"), "\uFEFFscript_name(\"Погода\")\nscript_description \"о погоде\"");
        File.WriteAllText(Path.Combine(f, "plain.lua"), "-- script_name(\"закомментировано\")\nprint(1)");
        File.WriteAllBytes(Path.Combine(f, "secret.luac"), new byte[] { 0x1B, 0x4C, 0x4A, 2 });
        File.WriteAllText(Path.Combine(f, "moonloader.log"), "лог"); File.WriteAllText(Path.Combine(f, "old.txt.disabled"), "не скрипт");
        File.WriteAllText(Path.Combine(f, "lib", "library.lua"), "библиотека");

        var l = Mods.Find(f);
        Check("найдены только скрипты", l.Select(m => m.FileName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "calc.lua", "plain.lua", "secret.luac", "utf.lua" }), string.Join(",", l.Select(m => m.FileName)));
        var calc = l.Single(m => m.FileName == "calc.lua"); var utf = l.Single(m => m.FileName == "utf.lua");
        Check("название, версия и автор в Windows-1251", calc.Title == "Калькулятор" && calc.Version == "1.2" && calc.Author == "by A" && calc.Enabled, calc.Title);
        Check("выключенный скрипт в UTF-8", utf.Title == "Погода" && utf.Description == "о погоде" && !utf.Enabled, utf.Title);
        Check("без названия берётся имя файла", l.Single(m => m.FileName == "plain.lua").Title == "plain");
        Check("скомпилированный помечен", l.Single(m => m.FileName == "secret.luac").Compiled && !calc.Compiled);

        var before = File.ReadAllBytes(calc.FullPath);
        Mods.SetEnabled(calc, false);
        Check("выключение переименовывает файл", File.Exists(Path.Combine(f, "calc.lua.disabled")) && !File.Exists(Path.Combine(f, "calc.lua")) && !Mods.Find(f).Single(m => m.FileName == "calc.lua").Enabled);
        Mods.SetEnabled(calc, true); Mods.SetEnabled(calc, true);
        Check("включение возвращает файл без изменений", File.ReadAllBytes(Path.Combine(f, "calc.lua")).SequenceEqual(before));
        File.WriteAllText(Path.Combine(f, "calc.lua.disabled"), "другой файл");
        Check("чужой файл не перезаписывается", Throws(() => Mods.SetEnabled(calc, false)) && File.ReadAllText(Path.Combine(f, "calc.lua.disabled")) == "другой файл" && File.Exists(Path.Combine(f, "calc.lua")));
        File.Delete(Path.Combine(f, "calc.lua.disabled"));

        var src = Path.Combine(dir, "новые"); Directory.CreateDirectory(src);
        var recycled = new List<string>(); Action<string> bin = p => { recycled.Add(Path.GetFileName(p)); File.Delete(p); }; // без настоящей корзины
        File.WriteAllText(Path.Combine(src, "new.lua"), "print(2)"); File.WriteAllText(Path.Combine(src, "utf.lua"), "print(3)"); File.WriteAllText(Path.Combine(src, "bad.exe"), "");
        Mods.Add(Path.Combine(src, "new.lua"), f, bin);
        Check("новый скрипт добавлен включённым", File.ReadAllText(Path.Combine(f, "new.lua")) == "print(2)" && recycled.Count == 0);
        Mods.Add(Path.Combine(src, "utf.lua"), f, bin);
        Check("замена сохраняет выключенное состояние", File.ReadAllText(Path.Combine(f, "utf.lua.disabled")) == "print(3)" && !File.Exists(Path.Combine(f, "utf.lua")) && recycled.SequenceEqual(new[] { "utf.lua.disabled" }));
        Check("не скрипт отклонён", Throws(() => Mods.Add(Path.Combine(src, "bad.exe"), f, bin)));
        Check("скрипт из самой папки отклонён", Throws(() => Mods.Add(Path.Combine(f, "new.lua"), f, bin)) && File.Exists(Path.Combine(f, "new.lua")));
        Check("при сбое замены прежний скрипт на месте", Throws(() => Mods.Add(Path.Combine(src, "utf.lua"), f, p => { throw new IOException(); })) && File.Exists(Path.Combine(f, "utf.lua.disabled")) && !Directory.GetFiles(f, "*.tmp").Any());
    }

    static void SetsOfScripts(string dir)
    {
        var home = Path.Combine(dir, "наборы"); var game = Path.Combine(home, @"game\arizona"); var ml = Path.Combine(game, "moonloader"); Directory.CreateDirectory(ml);
        var other = Path.Combine(home, @"game\rodina"); Directory.CreateDirectory(other);
        foreach (var n in new[] { "a.lua", "b.lua", "c.lua.disabled", "d.luac" }) File.WriteAllText(Path.Combine(ml, n), "-- " + n);
        Func<string> state = () => string.Join(" ", Mods.Find(ml).OrderBy(m => m.FileName, StringComparer.Ordinal).Select(m => (m.Enabled ? "+" : "-") + m.FileName));
        // То же, что делает окно: запомнить, как было, потом переименовать.
        Action<string, bool> turn = (names, on) => { var mods = Mods.Find(ml); ScriptSets.Remember(home, game, mods); foreach (var m in ScriptSets.ToSwitch(new ScriptSet { Files = names.Split(' ').ToList() }.In(mods), on)) Mods.SetEnabled(m, on); };
        Action restore = () => { var p = ScriptSets.Plan(ScriptSets.Load(home, game), Mods.Find(ml)); foreach (var m in p.Disable) Mods.SetEnabled(m, false); foreach (var m in p.Enable) Mods.SetEnabled(m, true); };
        Func<string> contents = () => string.Join("|", Mods.Find(ml).OrderBy(m => m.FileName, StringComparer.Ordinal).Select(m => m.FileName + "=" + File.ReadAllText(m.FullPath)));

        Check("наборы: файла нет, наборов нет", ScriptSets.Load(home, game).Sets.Count == 0 && !ScriptSets.CanRestore(home, game) && !File.Exists(Path.Combine(home, ScriptSets.FileName)));
        ScriptSets.Update(home, game, g => g.Sets.Add(new ScriptSet { Name = "Капт", Files = new List<string> { "A.lua", "c.lua", "gone.lua" } }));
        ScriptSets.Update(home, other, g => g.Sets.Add(new ScriptSet { Name = "Капт", Files = new List<string> { "x.lua" } }));
        var set = ScriptSets.Load(home, game).Sets.Single();
        Check("наборы: у каждой игры свои", set.Files.Count == 3 && ScriptSets.Load(home, other).Sets.Single().Files.Single() == "x.lua" && !File.ReadAllText(Path.Combine(home, ScriptSets.FileName)).Contains(dir));
        Check("наборы: скрипты находятся без учёта регистра, удалённый не мешает", set.In(Mods.Find(ml)).Count == 2);
        var sets = new List<ScriptSet> { set };
        Check("наборы: название", ScriptSets.Problem(sets, " ", null) != null && ScriptSets.Problem(sets, "капт", null) != null && ScriptSets.Problem(sets, "Фарм", null) == null && ScriptSets.Problem(sets, "Капт", new ScriptSet { Name = "Капт" }) == null && ScriptSets.Problem(sets, new string('я', 41), null) != null);

        string first = state(), text = contents();
        turn("a.lua c.lua", true); Check("набор включён, остальные не тронуты", state() == "+a.lua +b.lua +c.lua +d.luac", state());
        turn("a.lua c.lua", false); Check("набор выключен, остальные не тронуты", state() == "-a.lua +b.lua -c.lua +d.luac", state());
        turn("d.luac", false);
        restore(); Check("как было: возврат к состоянию до всех изменений", state() == first && !ScriptSets.CanRestore(home, game), state());
        Check("как было: содержимое файлов не изменилось", contents() == text, contents());

        // Игра вылетела или не запускалась: следующее изменение не затирает рабочее состояние.
        turn("c.lua", true); Check("как было: можно вернуть", ScriptSets.CanRestore(home, game));
        ScriptSets.MarkWorked(home, game, DateTime.UtcNow.AddHours(-1)); // запуск был раньше изменения и ничего о нём не говорит
        turn("b.lua", false); restore(); Check("как было: неудачные попытки не запоминаются", state() == first, state());
        turn("c.lua", true); Thread.Sleep(20); ScriptSets.MarkWorked(home, game, DateTime.UtcNow);
        Check("как было: после удачной игры ещё можно вернуть", ScriptSets.CanRestore(home, game));
        var good = state(); turn("b.lua", false); restore(); Check("как было: после удачной игры запоминается новое", state() == good, state());

        // Скрипт добавили, другой удалили.
        turn("b.lua", false); File.WriteAllText(Path.Combine(ml, "new.lua"), "-- new"); File.Delete(Path.Combine(ml, "d.luac"));
        var plan = ScriptSets.Plan(ScriptSets.Load(home, game), Mods.Find(ml));
        Check("как было: новый скрипт выключится, о пропавшем будет сказано", plan.Disable.Single().FileName == "new.lua" && plan.Enable.Single().FileName == "b.lua" && plan.Lost.Single() == "d.luac");
        restore(); Check("как было: новый скрипт не удалён", File.Exists(Path.Combine(ml, "new.lua.disabled")) && state() == "+a.lua +b.lua +c.lua -new.lua", state());

        // Один скрипт лежит дважды: ни одна копия не теряется.
        File.WriteAllText(Path.Combine(ml, "a.lua.disabled"), "вторая");
        Check("две копии: скрипт считается включённым", ScriptSets.ToSwitch(Mods.Find(ml).Where(m => m.FileName == "a.lua"), true).Count == 0);
        Check("две копии: выключение отказывается затирать", Throws(() => turn("a.lua", false)) && File.ReadAllText(Path.Combine(ml, "a.lua")) == "-- a.lua" && File.ReadAllText(Path.Combine(ml, "a.lua.disabled")) == "вторая");
        File.Delete(Path.Combine(ml, "a.lua.disabled"));

        var file = Path.Combine(home, ScriptSets.FileName);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) Check("наборы: занятый файл не считается пустым", Throws(() => ScriptSets.Update(home, game, g => { })) && !ScriptSets.CanRestore(home, game));
        Check("наборы: после этого всё на месте", ScriptSets.Load(home, game).Sets.Single().Name == "Капт");
        File.WriteAllText(file, "[null,{\"Game\":\"game\\\\arizona\",\"Sets\":[null,{\"Name\":\"x\"},{\"Name\":\"y\",\"Files\":[null,\"a.lua\"]}],\"Before\":{\"SavedTicks\":-1}}]");
        var odd = ScriptSets.Load(home, game); Check("наборы: странные записи пропущены", odd.Sets.Single().Files.Single() == "a.lua" && odd.Before == null);
        File.WriteAllText(file, "{сломано"); Check("наборы: испорченный файл сохранён отдельно", ScriptSets.Load(home, game).Sets.Count == 0 && File.ReadAllText(file + ".bad") == "{сломано");
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr LoadLibraryW(string name);

    /// <summary>Рядом с программой лежат копии системных DLL. Без защиты Windows берёт их, с защитой свои.</summary>
    static void SystemLibraries(string dir)
    {
        var own = AppDomain.CurrentDomain.BaseDirectory;
        string before = "avifil32.dll", after = "mspatcha.dll"; // самой программе эти библиотеки не нужны
        Func<string, string> from = name =>
        {
            if (LoadLibraryW(name) == IntPtr.Zero) return "не загрузилась";
            using (var me = System.Diagnostics.Process.GetCurrentProcess())
                return Path.GetDirectoryName(me.Modules.Cast<System.Diagnostics.ProcessModule>().First(m => m.ModuleName.Equals(name, StringComparison.OrdinalIgnoreCase)).FileName);
        };
        foreach (var name in new[] { before, after }) File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), name), Path.Combine(own, name), true);
        try
        {
            var unsafeFolder = from(before);
            Check("DLL: без защиты берётся файл рядом с программой", unsafeFolder.TrimEnd('\\').Equals(own.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase), unsafeFolder);
            var on = SystemDlls.OnlyFromWindows();
            var safeFolder = from(after);
            Check("DLL: с защитой берётся файл Windows", on && safeFolder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase), safeFolder);
        }
        finally { File.Delete(Path.Combine(own, after)); } // вторая копия загружена, её удалит следующий запуск
    }

    static void PortableMode(string dir)
    {
        string arizona = "arizona"; Project a = Project.All[0], r = Project.All[1];
        var home = Path.Combine(dir, "Мой лаунчер"); var own = Path.Combine(home, "game");
        Action<string> put = f => { Directory.CreateDirectory(f); File.WriteAllText(Path.Combine(f, Launch.GameExe), "x"); };
        put(own);
        Check("портативно: игра прямо в game", Launch.FindGame(a, home) == own && Launch.FindGame(r, home) != own);
        put(Path.Combine(own, "bin", arizona)); Check("портативно: игра в game\\bin\\arizona", Launch.FindGame(a, home) == Path.Combine(own, "bin", arizona));
        put(Path.Combine(own, arizona)); put(Path.Combine(own, "rodina"));
        Check("портативно: у каждого проекта своя папка", Launch.FindGame(a, home) == Path.Combine(own, arizona) && Launch.FindGame(r, home) == Path.Combine(own, "rodina"));

        var inside = Path.Combine(own, arizona); var near = Path.Combine(dir, "Игры рядом"); put(near);
        Check("путь внутри папки лаунчера", Portable.ToSaved(inside, home) == @"game\arizona" && Portable.ToSaved(home + "\\", home) == "." && Portable.IsBeside(inside, home) && !Portable.IsBeside(near, home) && !Portable.IsBeside(null, home));
        Check("похожее имя папки не считается вложенным", Portable.ToSaved(home + "2", home).StartsWith("\\"));
        var saved = Portable.ToSaved(near, home);
        Check("тот же диск: без буквы", saved == near.Substring(2) && Portable.FromSaved(saved, home) == near, saved);
        Check("другой диск: полный путь", Portable.ToSaved(@"Q:\Games\Arizona", home) == @"Q:\Games\Arizona");
        Check("лаунчер в корне флешки", Portable.ToSaved(@"Q:\game\arizona", @"Q:\") == @"game\arizona");
        Check("буква диска поменялась", Portable.FromSaved(saved, @"Q:\Лаунчер") == near);
        Check("прежние настройки с полным путём работают", Portable.FromSaved(near, home) == near);
        Check("игры нет или путь испорчен", Portable.FromSaved(null, home) == null && Portable.FromSaved("", home) == null && Portable.FromSaved(@"\нет такой", home) == null && Portable.FromSaved("a<b|c", home) == null);
        var moved = Path.Combine(dir, "Переехал"); Directory.Move(home, moved);
        Check("папка переехала вместе с игрой", Portable.FromSaved(@"game\arizona", moved) == Path.Combine(moved, @"game\arizona"));

        // Свои «Документы»: папка profile рядом с лаунчером.
        const string usual = @"%USERPROFILE%\Documents"; var profile = Path.Combine(moved, "profile"); var own2 = Path.Combine(profile, "Documents");
        Check("profile: обычные «Документы»", Portable.DocumentsIn(moved, usual) == own2 && Portable.DocumentsIn(moved, null) == own2 && Portable.WhyNot(moved, usual) == null);
        Check("profile: другое имя папки", Portable.DocumentsIn(moved, @"%userprofile%\Мои документы") == Path.Combine(profile, "Мои документы"));
        Check("profile: перенесённые «Документы» подменить нельзя", new[] { @"D:\Documents", @"%OneDrive%\Documents", @"%USERPROFILE%", @"%USERPROFILE%\%X%", @"\\server\docs" }.All(x => Portable.WhyNot(moved, x) != null));
        Check("profile: незнакомые игре буквы в пути", Portable.WhyNot(Path.Combine(dir, "\u6e38\u620f"), usual) != null);

        const string userFiles = "GTA San Andreas User Files"; var docs = Path.Combine(dir, "Документы"); var user = Path.Combine(docs, userFiles); var mine = Path.Combine(own2, userFiles);
        Portable.Prepare(a, moved, usual, docs);
        Check("profile: настроек ещё нет, папки созданы", Directory.Exists(own2) && Directory.Exists(Path.Combine(profile, @"AppData\Local")) && Directory.Exists(Path.Combine(profile, @"AppData\Roaming")) && !Directory.Exists(mine));
        Directory.CreateDirectory(Path.Combine(user, "SAMP")); File.WriteAllText(Path.Combine(user, "arizona.set"), "мои"); File.WriteAllText(Path.Combine(user, @"SAMP\sa-mp.cfg"), "cfg"); File.WriteAllText(Path.Combine(user, @"SAMP\chatlog.txt"), "переписка");
        Portable.Prepare(a, moved, usual, docs);
        Check("profile: скопированы только настройки, оригиналы целы", Directory.GetFiles(mine, "*", SearchOption.AllDirectories).Length == 2 && File.ReadAllText(Path.Combine(mine, "arizona.set")) == "мои" && Directory.GetFiles(user, "*", SearchOption.AllDirectories).Length == 3);
        File.WriteAllText(Path.Combine(mine, "arizona.set"), "портативные"); Portable.Prepare(a, moved, usual, docs);
        Check("profile: портативные настройки не заменяются", File.ReadAllText(Path.Combine(mine, "arizona.set")) == "портативные" && File.ReadAllText(Path.Combine(user, "arizona.set")) == "мои");

        // Заглушка сама спрашивает у Windows, где «Документы», как это делает игра.
        var exe = Path.Combine(moved, @"game\arizona", Launch.GameExe); File.Copy(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "FakeGame.exe"), exe, true);
        var g = Path.GetDirectoryName(exe); var real = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); var local = Path.Combine(profile, @"AppData\Local");
        if (Portable.WhyNot(moved, Portable.RegisteredDocuments()) != null) Console.WriteLine("      на этом компьютере «Документы» подменить нельзя, запуск с profile не проверен");
        else
        {
            var got = RunFake(g, () => Launch.Start(g, "x", Portable.Variables(moved)));
            Check("profile: игра видит свои «Документы»", got.Length == 7 && got[3] == Portable.DocumentsIn(moved, Portable.RegisteredDocuments()) && got[4] == local && got[5] == local, string.Join(" | ", got));
            got = RunFake(g, () => Preload.Start(g, "x", new string[0], Portable.Variables(moved)));
            Check("profile: то же вместе с загрузкой DLL", got.Length == 7 && got[3] == Portable.DocumentsIn(moved, Portable.RegisteredDocuments()) && got[4] == local && got[5] == local && got[6] == Environment.GetEnvironmentVariable("PATH"), string.Join(" | ", got));
        }
        var normal = RunFake(g, () => Launch.Start(g, "x")); var normalDlls = RunFake(g, () => Preload.Start(g, "x", new string[0]));
        Check("обычный запуск: прежние «Документы»", normal[3] == real && normalDlls[3] == real && Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) == real);
    }
    static void GameUpdating(string dir)
    {
        var game = Path.Combine(dir, "обновляемая"); var stage = Path.Combine(dir, "update"); var backup = Path.Combine(dir, "replaced"); Directory.CreateDirectory(Path.Combine(game, "models")); Directory.CreateDirectory(Path.Combine(game, "moonloader"));
        var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc); const long d1 = 1700000000, d2 = 1700100000;
        Func<string, string, string, long, string> entry = (type, name, text, date) => "{\"type\":\"" + type + "\",\"name\":\"" + name + "\",\"size\":" + System.Text.Encoding.UTF8.GetByteCount(text) + ",\"date_change\":" + date + ",\"hash\":\"" + Hash(text) + "\"}";
        Func<string, long, string> list = (n, date) => "{\"data\":[" + string.Join(",", entry("check", "core $1.asi", "core" + n, date), entry("file", "a.img", "archive" + n, date), entry("file", "same.img", "same", d1), entry("file", "stream.ini", "ini" + n, date), entry("file", "game.dat", "dat" + n, date), entry("res", "UserLimits.ini", "limits" + n, date),
            entry("file", "off.asi", "off" + n, date), "{\"type\":\"delete\",\"name\":\"old.ide\",\"date\":1}", entry("file", "..", "x", date),
            "{\"type\":\"dir\",\"name\":\"models\",\"data\":[" + Variant("trees.img", "default", "old trees" + n) + "," + Variant("trees.img", "future", "new trees" + n) + "]}") + "]}";
        Action<string, string, long> put = (name, text, date) => { var f = Path.Combine(game, name); File.WriteAllText(f, text); File.SetLastWriteTimeUtc(f, epoch.AddSeconds(date)); };
        Func<string, string> read = name => File.Exists(Path.Combine(game, name)) ? File.ReadAllText(Path.Combine(game, name)) : null;
        put("core $1.asi", "core1", d1); put("a.img", "archive1", d1); put("same.img", "same", d1); put("stream.ini", "ini1", d1); put("game.dat", "dat1", d1); put("UserLimits.ini", "мои пределы", d1); put("off.asi.disabled", "off1", d1); put(@"models\trees.img", "old trees1", d1); put(@"moonloader\my.lua", "скрипт", d1);

        var old = GameUpdate.Parse(list("1", d1), Graphics.Old); var fresh = GameUpdate.Parse(list("2", d2), Graphics.Old);
        Check("обновление: разбор списка", old.Count == 8 && old.All(f => f.Target != "old.ide" && !f.Target.Contains("..")) && old[0].UrlPath == "core%20%241.asi" && old.Single(f => f.Target == @"models\trees.img").UrlPath == "models/trees.img_default", string.Join(",", old.Select(f => f.UrlPath)));
        Check("обновление: вариант графики", GameUpdate.Parse(list("1", d1), Graphics.New).Single(f => f.Target == @"models\trees.img").UrlPath == "models/trees.img_future");
        var known = new Dictionary<string, string>(); var plan = GameUpdate.Check(old, game, known);
        Check("обновление: свежей игре ничего не нужно", plan.Download.Count == 0 && plan.Kept.Count == 0 && plan.Checked == 8 && known.Count == 6, plan.Download.Count + " " + known.Count);
        var knownFile = GameUpdate.InstalledPath(dir, Project.All[0]); GameUpdate.SaveInstalled(knownFile, known);
        Check("обновление: память о файлах сохраняется", GameUpdate.LoadInstalled(knownFile).Count == 6 && GameUpdate.LoadInstalled(knownFile + "x").Count == 0);
        File.WriteAllText(knownFile, "испорчен"); Check("обновление: испорченная память не мешает", GameUpdate.LoadInstalled(knownFile).Count == 0);

        plan = GameUpdate.Check(fresh, game, new Dictionary<string, string>(known));
        Check("обновление: найдены только изменённые", string.Join(",", plan.Download.Select(f => f.Target)) == @"core $1.asi,a.img,stream.ini,game.dat,models\trees.img" && plan.Own.Count == 0 && plan.Kept.Count == 0, string.Join(",", plan.Download.Select(f => f.Target)));
        plan = GameUpdate.Check(fresh, game, new Dictionary<string, string>());
        Check("обновление: без памяти настройки не трогаются", plan.Kept.SequenceEqual(new[] { "stream.ini", "game.dat" }) && plan.Own.Count == plan.Download.Count && plan.Download.Count == 3);
        put("a.img", "мой архив", d1 + 5000); put("stream.ini", "моё", d1 + 5000); put("same.img", "same", d1 + 5000);
        plan = GameUpdate.Check(fresh, game, known);
        Check("обновление: свои файлы замечены", plan.Kept.SequenceEqual(new[] { "stream.ini" }) && plan.Own.Single().Target == "a.img" && plan.Download.All(f => f.Target != "same.img") && plan.Signature.Length == 32);
        File.Delete(Path.Combine(game, "game.dat")); plan = GameUpdate.Check(fresh, game, known); Check("обновление: пропавший файл вернётся", plan.Download.Any(f => f.Target == "game.dat"));

        // Мод вместо официального файла это не обновление, пока Arizona сама не выпустит новый файл.
        var mine = GameUpdate.Check(old, game, known); GameUpdate.LeaveReplaced(mine, game, known);
        Check("моды: замена не считается обновлением", mine.Replaced.Single().Target == "a.img" && mine.Own.Count == 0 && mine.Download.Single().Target == "game.dat", string.Join(",", mine.Download.Select(f => f.Target)));
        Check("моды: в перечне останутся", UpdateFiles.Of(mine, game, false).Single(c => c.Target == "a.img").Kind == ChangeKind.Kept);
        mine = GameUpdate.Check(fresh, game, known); GameUpdate.LeaveReplaced(mine, game, known);
        Check("моды: настоящее обновление видно", mine.Replaced.Count == 0 && mine.Own.Single().Target == "a.img" && mine.Download.Any(f => f.Target == "a.img"));
        var forgot = new Dictionary<string, string>(known); forgot.Remove("a.img"); mine = GameUpdate.Check(old, game, forgot); GameUpdate.LeaveReplaced(mine, game, forgot);
        Check("моды: без памяти о файле решает игрок", mine.Replaced.Count == 0 && mine.Own.Single().Target == "a.img");
        put("core $1.asi", "чужая программа", d1); put("a.img", "", d1 + 5000); mine = GameUpdate.Check(old, game, known); GameUpdate.LeaveReplaced(mine, game, known);
        Check("моды: изменённая программа и пустой файл не скрыты", mine.Replaced.Count == 0 && mine.Own.Count == 2, string.Join(",", mine.Own.Select(f => f.Target)));
        put("core $1.asi", "core1", d1); put("a.img", "мой архив", d1 + 5000);

        // Перечень для окна «Что изменится»: game.dat раньше стоял и пропал, а о модели лаунчер ничего не помнит, значит, она новая.
        var brandNew = GameUpdate.Parse("{\"data\":[" + entry("file", "car.dff", "car", d2) + "]}", Graphics.Old).Single(); plan.Download.Add(brandNew);
        var changes = UpdateFiles.Of(plan, game, false); Func<ChangeKind, string> of = k => string.Join(",", changes.Where(c => c.Kind == k).Select(c => c.Target));
        Check("что изменится: новые, пропавшие, свои и оставленные", of(ChangeKind.New) == "car.dff" && of(ChangeKind.Missing) == "game.dat" && of(ChangeKind.Own) == "a.img" && of(ChangeKind.Kept) == "stream.ini" && of(ChangeKind.Changed) == @"core $1.asi,models\trees.img", string.Join(",", changes.Select(c => c.Kind + " " + c.Target)));
        Check("что изменится: при починке новых нет", UpdateFiles.Of(plan, game, true).Count(c => c.Kind == ChangeKind.Missing) == 2 && UpdateFiles.Of(plan, game, true).All(c => c.Kind != ChangeKind.New));
        Check("что изменится: поиск", UpdateFiles.Find(changes, null, " MODELS/tr ").Single().Target == @"models\trees.img" && UpdateFiles.Find(changes, ChangeKind.New, "a").Single().Target == "car.dff" && UpdateFiles.Find(changes, ChangeKind.New, "img").Count == 0 && UpdateFiles.Find(changes, null, null).Count == changes.Count);
        Check("что изменится: размеры", new FileChange { Kind = ChangeKind.Changed, OldSize = 120000000, NewSize = 134000000 }.SizeText == "120 МБ → 134 МБ" && new FileChange { Kind = ChangeKind.New, OldSize = -1, NewSize = 1500 }.SizeText == "2 КБ" && new FileChange { Kind = ChangeKind.Changed, OldSize = 1400, NewSize = 1500 }.SizeText == "2 КБ");
        brandNew.Date = 1577836800; Check("что изменится: дата-заглушка не показывается", UpdateFiles.Of(plan, game, false).Single(c => c.Target == "car.dff").Date == null);
        brandNew.Date = 1796065765; Check("что изменится: настоящая дата показывается", UpdateFiles.Of(plan, game, false).Single(c => c.Target == "car.dff").Date.Value.Year == 2026);
        plan.Download.Remove(brandNew);

        // Скачивание со своего сервера: первый ответ на каждый файл испорчен, помогает повтор.
        var port = new Random().Next(20000, 60000); var seen = new HashSet<string>(); var requests = 0; var spoil = true;
        var texts = new Dictionary<string, string> { { "core $1.asi", "core2" }, { "a.img", "archive2" }, { "game.dat", "dat2" }, { "trees.img_default", "old trees2" } };
        var server = new System.Net.HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start();
        System.Threading.Tasks.Task.Run(() =>
        {
            while (server.IsListening)
                try
                {
                    var c = server.GetContext(); requests++; var name = Path.GetFileName(c.Request.Url.LocalPath);
                    var b = System.Text.Encoding.UTF8.GetBytes(texts[name]); if (spoil && seen.Add(name)) b[0] ^= 1;
                    c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close();
                }
                catch (Exception) { }
        });
        var url = "http://localhost:" + port + "/"; long total = 0;
        Check("обновление: остановка", Error(() => GameUpdate.DownloadAsync(plan.Download, url, stage, n => { throw new OperationCanceledException(); }).GetAwaiter().GetResult()) != "" && plan.Download.All(f => !GameUpdate.IsStaged(stage, f)) && read("a.img") == "мой архив");
        Check("обновление: без скачанного не ставится", Throws(() => GameUpdate.Install(plan, game, stage, backup, known)) && read("core $1.asi") == "core1");
        GameUpdate.DownloadAsync(plan.Unique.ToList(), url, stage, n => total = n).GetAwaiter().GetResult();
        Check("обновление: скачано с повтором, игра ещё прежняя", plan.Unique.All(f => GameUpdate.IsStaged(stage, f)) && total == plan.Size && read("core $1.asi") == "core1", total + " " + plan.Size);
        server.Stop();

        using (File.Open(Path.Combine(game, @"models\trees.img"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Check("обновление: файл занят, ошибка", Throws(() => GameUpdate.Install(plan, game, stage, backup, known)));
        Check("обновление: всё вернулось, скачанное цело", read("core $1.asi") == "core1" && read("a.img") == "мой архив" && read("game.dat") == null && Directory.GetFiles(game, "*.update-old", SearchOption.AllDirectories).Length == 0 && plan.Unique.All(f => GameUpdate.IsStaged(stage, f)));
        File.SetAttributes(Path.Combine(game, "core $1.asi"), FileAttributes.ReadOnly);
        GameUpdate.Install(plan, game, stage, backup, known);
        Check("обновление: установлено", read("core $1.asi") == "core2" && read("a.img") == "archive2" && read("game.dat") == "dat2" && read(@"models\trees.img") == "old trees2" && File.GetLastWriteTimeUtc(Path.Combine(game, "a.img")) == epoch.AddSeconds(d2));
        Check("обновление: своё не тронуто", read("stream.ini") == "моё" && read("UserLimits.ini") == "мои пределы" && read("off.asi") == null && read(@"moonloader\my.lua") == "скрипт");
        Check("обновление: копия своего файла", Directory.GetFiles(backup, "*", SearchOption.AllDirectories).Single() == Path.Combine(backup, "a.img") && File.ReadAllText(Path.Combine(backup, "a.img")) == "мой архив" && Directory.GetFiles(game, "*.update-old", SearchOption.AllDirectories).Length == 0 && !Directory.Exists(stage));
        plan = GameUpdate.Check(fresh, game, known); Check("обновление: второй раз не нужно", plan.Download.Count == 0 && plan.Kept.Count == 1);

        // Компьютер выключили посреди установки: один файл ещё не поставлен, у другого осталась прежняя копия, третий был изменён игроком.
        File.Move(Path.Combine(game, "game.dat"), Path.Combine(game, "game.dat.update-old")); put("core $1.asi.update-old", "core2", d2); put("same.img.update-old", "мой same", d1); var backup2 = Path.Combine(dir, "replaced2");
        GameUpdate.Recover(fresh, game, backup2, known);
        Check("обновление: восстановление после сбоя", read("game.dat") == "dat2" && read("core $1.asi") == "core2" && read("same.img") == "same" && Directory.GetFiles(game, "*.update-old").Length == 0 && Directory.GetFiles(backup2).Single().EndsWith("same.img"));
        var twins = GameUpdate.Parse("{\"data\":[" + entry("file", "t1.txt2", "twin", d1) + "," + entry("file", "t2.txt2", "twin", d1) + "]}", Graphics.Old); plan = GameUpdate.Check(twins, game, known); Directory.CreateDirectory(stage); File.WriteAllText(Path.Combine(stage, Hash("twin")), "twin");
        GameUpdate.Install(plan, game, stage, backup, known); Check("обновление: одинаковые файлы скачиваются один раз", plan.Unique.Count() == 1 && read("t1.txt2") == "twin" && read("t2.txt2") == "twin");
    }

    /// <summary>«Починить игру» и «Сбросить игру» на поддельной папке.</summary>
    static void FullCheckAndReset(string dir)
    {
        var home = Path.Combine(dir, "сброс"); var game = Path.Combine(home, "game", "arizona"); var stage = Path.Combine(home, "update", "arizona"); const long d = 1700000000; var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Func<string, string, string, string> entry = (type, name, text) => "{\"type\":\"" + type + "\",\"name\":\"" + name + "\",\"size\":" + System.Text.Encoding.UTF8.GetByteCount(text) + ",\"date_change\":" + d + ",\"hash\":\"" + Hash(text) + "\"}";
        var json = "{\"data\":[" + string.Join(",", entry("check", "gta_sa.exe", "game"), entry("file", "a.img", "archive"), entry("file", "b.img", "second"), entry("file", "stream.ini", "ini"), entry("res", "User.ini", "limits"), entry("file", "off.asi", "off"),
            "{\"type\":\"file\",\"name\":\"odd.bin\",\"size\":1,\"hash\":\"нет\"}", "{\"type\":\"delete\",\"name\":\"old.ide\"}",
            "{\"type\":\"dir\",\"name\":\"models\",\"data\":[" + Variant("trees.img", "default", "old trees") + "," + Variant("trees.img", "future", "new trees") + "]}", "{\"type\":\"dir\",\"name\":\"cleo\",\"data\":[" + entry("file", "Ini.cleo", "cleo") + "]}") + "]}";
        Action<string, string> put = (name, text) => { var f = Path.Combine(game, name); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); File.SetLastWriteTimeUtc(f, epoch.AddSeconds(d)); };
        Func<string, string> read = name => File.Exists(Path.Combine(game, name)) ? File.ReadAllText(Path.Combine(game, name)) : null;
        Func<string> snapshot = () => string.Join("\n", Directory.GetFiles(game, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).Select(f => f + "=" + File.ReadAllText(f)));
        Action clean = () => { if (Directory.Exists(game)) Directory.Delete(game, true); put("gta_sa.exe", "game"); put("a.img", "archive"); put("b.img", "second"); put("stream.ini", "ini"); put("User.ini", "limits"); put("off.asi", "off"); put("odd.bin", "?"); put(@"models\trees.img", "old trees"); put(@"cleo\Ini.cleo", "cleo"); };
        Action<UpdatePlan> stageAll = p => { Directory.CreateDirectory(stage); var texts = new[] { "game", "archive", "second", "ini", "limits", "off", "old trees", "cleo" }; foreach (var f in p.Unique) File.WriteAllText(Path.Combine(stage, f.Hash.ToLowerInvariant()), texts.Single(x => Hash(x).Equals(f.Hash, StringComparison.OrdinalIgnoreCase))); };
        var files = GameUpdate.Parse(json, Graphics.Old); var known = new Dictionary<string, string>();
        Func<ResetPlan> prepare = () => { var p = new ResetPlan { Game = game, Update = GameUpdate.Check(files, game, known, new FullCheck { WithDisabled = true }) }; GameReset.Scan(p, GameUpdate.Names(json), home, Path.Combine(home, "OpenLauncher.exe")); return p; };
        Func<IEnumerable<ExtraFile>, string> names = e => string.Join(",", e.Select(x => x.Target));

        clean(); GameUpdate.Check(files, game, known);
        Check("сброс: чистой игре ничего не нужно", prepare().Empty && GameReset.WhyNot(game, files) == null, names(prepare().Extras) + GameReset.WhyNot(game, files));

        // Починка: файл испорчен, но размер и время прежние.
        put("a.img", "archivX"); put("stream.ini", "моё"); put("User.ini", "мои"); File.Move(Path.Combine(game, "off.asi"), Path.Combine(game, "off.asi.disabled")); File.Delete(Path.Combine(game, "b.img")); put(@"moonloader\my.lua", "скрипт");
        long last = 0, all = 0; var quick = GameUpdate.Check(files, game, known); var plan = GameUpdate.Check(files, game, known, new FullCheck { Progress = (n, of) => { last = n; all = of; } });
        Check("починка: порча при том же размере и времени видна только полной сверке", quick.Download.Single().Target == "b.img" && string.Join(",", plan.Download.Select(f => f.Target)) == "a.img,b.img", string.Join(",", plan.Download.Select(f => f.Target)));
        Check("починка: настройки и выключенное не тронуты, ход показан", plan.Kept.SequenceEqual(new[] { "stream.ini" }) && plan.Editable.Single().Target == "User.ini" && plan.Own.Single().Target == "a.img" && last > 0 && last < all);
        Check("починка: останавливается", Throws(() => GameUpdate.Check(files, game, known, new FullCheck { Progress = (n, of) => { throw new OperationCanceledException(); } })));
        var copies = Path.Combine(home, "replaced", "1"); stageAll(plan); GameUpdate.Install(plan, game, stage, copies, known);
        Check("починка: файлы вернулись, своё цело, копия есть", read("a.img") == "archive" && read("b.img") == "second" && read("stream.ini") == "моё" && read("User.ini") == "мои" && read("off.asi") == null && read(@"moonloader\my.lua") == "скрипт" && File.ReadAllText(Path.Combine(copies, "a.img")) == "archivX");

        // Сброс: моды, плагины, журналы, настройки, скриншоты.
        Check("сброс: виды файлов", new[] { @"moonloader\config\x.ini", @"moonloader\moonloader.log", "MoonLoader.asi", "lua51.dll", @"modloader\car\handling.cfg", @"cleo\x.cs" }.All(f => GameReset.KindOf(f) == ExtraKind.Mod) &&
            new[] { "hack.asi", "x.asi.disabled", @"SAMPFUNCS\p.sf", @"logs\a.dll", @"screens\x.asi" }.All(f => GameReset.KindOf(f) == ExtraKind.Plugin || f.StartsWith("moonloader")) &&
            new[] { "!GAMELOG.txt", @"logs\1.txt", "cleo.log", @"cef\!CEFLOG.txt", @"cef\!CEFHOST.txt", "sa-mp-000.png", @"moonloader\config\chatlog\1.txt", @"moonloader\Screenshots\1.jpg", @"crashlog\1.dmp" }.All(f => GameReset.KindOf(f) == ExtraKind.Own) &&
            new[] { @"core\core.cfg", "ModernCore.ini", "startup.cfg" }.All(f => GameReset.KindOf(f) == ExtraKind.Setting) && GameReset.KindOf(@"models\old.txd") == ExtraKind.Other && GameReset.KindOf(@"moonloader\screen.lua") == ExtraKind.Mod);
        put("a.img", "мой мод"); put("MoonLoader.asi", "ml"); put(@"moonloader\lib\x\y.lua", "y"); put("hack.asi", "h"); put("old.ide", "o"); put("core.cfg", "c"); put("!GAMELOG.txt", "журнал"); put("sa-mp-000.png", "снимок"); put(@"moonloader\config\chatlog\1.txt", "чат"); put(@"cleo\my.cs", "m"); put(@"rodina\gta_sa.exe", "другая"); put(@"rodina\my.asi", "r");
        var outside = Path.Combine(dir, "снаружи"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "важное.asi"), "важное"); var link = Path.Combine(game, "ссылка");
        using (var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + outside + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) mk.WaitForExit();
        File.SetAttributes(Path.Combine(game, "hack.asi"), FileAttributes.ReadOnly);
        var before = snapshot(); var reset = prepare();
        Check("сброс: найдено только лишнее", names(reset.Remove(false)) == @"cleo\my.cs,MoonLoader.asi,moonloader\lib\x\y.lua,moonloader\my.lua,hack.asi,off.asi.disabled,old.ide", names(reset.Remove(false)));
        Check("сброс: журналы, чат и снимки останутся", names(reset.Of(ExtraKind.Own)) == @"!GAMELOG.txt,moonloader\config\chatlog\1.txt,sa-mp-000.png", names(reset.Of(ExtraKind.Own)));
        Check("сброс: ссылка и другая игра пропущены, неполная запись списка не лишняя", reset.Links.SequenceEqual(new[] { "ссылка" }) && reset.Extras.All(e => !e.Target.StartsWith("rodina") && e.Target != "odd.bin" && e.Target != @"models\trees.img"));
        Check("сброс: настройки только по галочке", names(reset.Of(ExtraKind.Setting)) == "core.cfg" && reset.SettingsCount == 3 && reset.Files(false).Download.Count == 2 && reset.Files(true).Download.Count == 4 && reset.Remove(true).Count == 8);
        Check("сброс: просмотр ничего не меняет", snapshot() == before);
        var backup = Path.Combine(home, "replaced", "2");
        Check("сброс: без скачанного не начинается", Throws(() => GameReset.Run(reset, false, stage, backup, known)) && snapshot() == before && !Directory.Exists(backup));
        stageAll(reset.Files(true));
        using (File.Open(Path.Combine(game, "old.ide"), FileMode.Open, FileAccess.Read, FileShare.Read)) Check("сброс: лишний файл занят, всё вернулось", Throws(() => GameReset.Run(reset, false, stage, backup, known)) && snapshot() == before && !Directory.Exists(backup));
        using (File.Open(Path.Combine(game, "a.img"), FileMode.Open, FileAccess.Read, FileShare.Read)) Check("сброс: файл игры занят, всё вернулось", Throws(() => GameReset.Run(reset, false, stage, backup, known)) && snapshot() == before && !Directory.Exists(backup));
        put("позже.asi", "новый"); GameReset.Run(reset, false, stage, backup, known);
        Check("сброс: игра чистая", read("a.img") == "archive" && read("off.asi") == "off" && read("MoonLoader.asi") == null && read("hack.asi") == null && read("old.ide") == null && !Directory.Exists(Path.Combine(game, @"moonloader\lib")) && read(@"cleo\Ini.cleo") == "cleo");
        Check("сброс: настройки, журналы, чат, снимки и другая игра целы", read("stream.ini") == "моё" && read("User.ini") == "мои" && read("core.cfg") == "c" && read("!GAMELOG.txt") == "журнал" && read("sa-mp-000.png") == "снимок" && read(@"moonloader\config\chatlog\1.txt") == "чат" && read(@"rodina\my.asi") == "r");
        Check("сброс: чего не было в перечне, не тронуто", read("позже.asi") == "новый");
        Check("сброс: всё убранное лежит в копии по тем же путям", Directory.GetFiles(backup, "*", SearchOption.AllDirectories).Length == 8 && File.ReadAllText(Path.Combine(backup, "a.img")) == "мой мод" && File.ReadAllText(Path.Combine(backup, @"moonloader\lib\x\y.lua")) == "y" && File.ReadAllText(Path.Combine(outside, "важное.asi")) == "важное");
        reset = prepare(); stageAll(reset.Files(true)); GameReset.Run(reset, true, stage, Path.Combine(home, "replaced", "3"), known);
        Check("сброс: с галочкой уходят и настройки", read("stream.ini") == "ini" && read("User.ini") == "limits" && read("core.cfg") == null && read("позже.asi") == null && File.ReadAllText(Path.Combine(home, "replaced", "3", "stream.ini")) == "моё" && prepare().Empty);

        // Лишнее внутри ссылки и подмена папки ссылкой после просмотра.
        put(@"plugins\x.asi", "x"); reset = prepare(); Directory.Delete(Path.Combine(game, "plugins"), true);
        using (var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(game, "plugins") + "\" \"" + outside + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) mk.WaitForExit();
        File.WriteAllText(Path.Combine(outside, "x.asi"), "чужой"); Check("сброс: за ссылку не выходит", Throws(() => GameReset.Run(reset, false, stage, Path.Combine(home, "replaced", "4"), known)) && File.Exists(Path.Combine(outside, "x.asi")));
        Directory.Delete(Path.Combine(game, "plugins")); Directory.Delete(link);

        // Лаунчер прямо в папке игры: его файлы и папки не лишние.
        put("OpenLauncher.exe", "l"); put("Мой лаунчер.exe", "l"); put("settings.json", "{}"); put("files-arizona.json", "{}"); put(@"replaced\1\a.asi", "a"); put(@"profile\Documents\x.txt", "x"); put("лишний.asi", "z");
        reset = new ResetPlan { Game = game, Update = new UpdatePlan() }; GameReset.Scan(reset, GameUpdate.Names(json), game + "\\", Path.Combine(game, "Мой лаунчер.exe"));
        Check("сброс: лаунчер в папке игры не лишний", names(reset.Remove(true)) == "лишний.asi", names(reset.Remove(true)));

        var poor = Path.Combine(dir, "почти пусто"); Directory.CreateDirectory(poor); File.WriteAllText(Path.Combine(poor, "gta_sa.exe"), "x");
        Check("сброс: опасные папки отклонены", GameReset.WhyNot(poor, files) != null && GameReset.WhyNot(@"C:\", files) != null && GameReset.WhyNot(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), files) != null && GameReset.WhyNot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\", files) != null && GameReset.WhyNot(game, new List<GameFile>()) != null);
    }

    /// <summary>Загрузка в несколько потоков со своего сервера: обрывы, докачка, остановка.</summary>
    static void LauncherUpdate(string dir)
    {
        var d = Path.Combine(dir, "лаунчер"); Directory.CreateDirectory(d);
        var exe = Path.Combine(d, "Мой лаунчер.exe"); string mode = Path.Combine(d, "mode.txt"), started = Path.Combine(d, "started.txt");
        var bin = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        var body = File.ReadAllBytes(Path.Combine(bin, "FakeLauncher.exe")); var sum = ModernCore.Sha256(Path.Combine(bin, "FakeLauncher.exe"));
        var before = File.ReadAllBytes(Path.Combine(bin, "FakeGame.exe")); // «прежняя версия», 0.0.0
        var port = new Random().Next(20000, 60000); var host = "http://localhost:" + port + "/";
        var source = new ReleaseSource { Api = host + "latest", Downloads = host + "download/", Pages = host + "tag/", Allowed = u => u.Port == port };
        string open, foreign; var secret = Signer.Create("пароль для проверки", out open); var stranger = Signer.Create("чужой пароль 123", out foreign);
        source.Keys = new[] { open };
        var signature = Signer.Sign(body, secret, "пароль для проверки"); var bySomeoneElse = Signer.Sign(body, stranger, "чужой пароль 123"); var served_sig = signature;
        Func<string, string, string, string> answer = (tag, digest, more) => "{\"tag_name\":\"" + tag + "\"" + more + ",\"assets\":[{\"name\":\"other.zip\",\"size\":1},{\"name\":\"OpenLauncher.exe.sig\",\"size\":513},{\"name\":\"OpenLauncher.exe\",\"size\":" + body.Length +
            (digest == null ? "" : ",\"digest\":\"" + digest + "\"") + ",\"browser_download_url\":\"https://evil.example/OpenLauncher.exe\"}]}";
        var now = new Version(1, 1, 0, 0); var good = answer("v9.8.7", "sha256:" + sum, ",\"draft\":false,\"prerelease\":false");
        var r = SelfUpdate.Parse(good, source, now);
        Check("обновление лаунчера: найдено, адрес только свой", r.Version == new Version(9, 8, 7) && r.Url == host + "download/v9.8.7/OpenLauncher.exe" && r.Sha256 == sum && r.Size == body.Length, r.Url);
        Check("обновление лаунчера: та же, прошлая и пробная не предлагаются", new[] { "v1.1.0", "v1.1", "1.0.9", "v0.9" }.All(t => SelfUpdate.Parse(answer(t, null, ""), source, now) == null) &&
            SelfUpdate.Parse(good.Replace("\"prerelease\":false", "\"prerelease\":true"), source, now) == null && SelfUpdate.Parse(good.Replace("\"draft\":false", "\"draft\":true"), source, now) == null);
        Check("обновление лаунчера: 1.10 новее 1.9", SelfUpdate.Parse(answer("v1.10", "sha256:" + sum, ""), source, new Version(1, 9, 0, 0)) != null);
        foreach (var bad in new[] { answer("v9.8.7", null, ""), answer("v9.8.7", "md5:" + sum, ""), answer("v9.8.7/../../x", "sha256:" + sum, ""), good.Replace("OpenLauncher.exe\"", "x.exe\""), good.Replace("OpenLauncher.exe.sig", "x.sig"), good.Replace("\"size\":" + body.Length, "\"size\":-1"), "{}", "[]", "<html>" })
            Check("обновление лаунчера: отклонён ответ " + bad.Substring(0, Math.Min(bad.Length, 30)), Throws(() => SelfUpdate.Parse(bad, source, now)));
        Func<string, bool> allowed = u => ReleaseSource.GitHub.Allowed(new Uri(u));
        Check("обновление лаунчера: только GitHub и только HTTPS", allowed("https://github.com/a") && allowed("https://release-assets.githubusercontent.com/a") && allowed(ReleaseSource.GitHub.Api) &&
            !allowed("http://github.com/a") && !allowed("https://github.com.evil.example/a") && !allowed("https://evilgithubusercontent.com/a") && !allowed("https://github.com:444/a"));

        string redirect = null; var served = body; var paths = new List<string>();
        var server = new System.Net.HttpListener(); server.Prefixes.Add(host); server.Start();
        System.Threading.Tasks.Task.Run(() => { while (server.IsListening) try {
            var c = server.GetContext(); var path = c.Request.Url.AbsolutePath; lock (paths) paths.Add(path);
            if (path == "/latest") { var t = System.Text.Encoding.UTF8.GetBytes(good); c.Response.OutputStream.Write(t, 0, t.Length); }
            else if (path == "/download/v9.8.7/OpenLauncher.exe.sig") { var t = System.Text.Encoding.UTF8.GetBytes(served_sig); c.Response.OutputStream.Write(t, 0, t.Length); }
            else if (path == "/missing") c.Response.StatusCode = 404;
            else if (path == "/file") c.Response.OutputStream.Write(served, 0, served.Length);
            else { c.Response.StatusCode = 302; c.Response.Headers["Location"] = redirect; }
            c.Response.Close(); } catch (Exception) { } });
        Action reset = () => { foreach (var f in Directory.GetFiles(d)) File.Delete(f); File.WriteAllBytes(exe, before); File.WriteAllText(Path.Combine(d, "settings.json"), "мои"); };
        Func<string> files = () => string.Join(",", Directory.GetFiles(d).Select(Path.GetFileName).Where(f => f != "mode.txt" && f != "started.txt").OrderBy(f => f, StringComparer.Ordinal));
        const string clean = "settings.json,Мой лаунчер.exe";
        Func<bool> untouched = () => files() == clean && File.ReadAllBytes(exe).SequenceEqual(before);
        Func<bool> refuses = () => Throws(() => SelfUpdate.DownloadAsync(source, r, exe).Wait());

        Check("обновление лаунчера: ответ сервера", SelfUpdate.FindAsync(source, now).Result.Version == r.Version);
        Check("обновление лаунчера: закрытый репозиторий даёт ошибку", Throws(() => SelfUpdate.FindAsync(new ReleaseSource { Api = host + "missing", Allowed = source.Allowed }, now).Wait()));
        reset(); redirect = "http://127.0.0.1:1/file";
        Check("обновление лаунчера: посторонняя переадресация отклонена", refuses() && untouched(), files());
        redirect = host + "file"; served = body.ToArray(); served[served.Length - 1] ^= 1;
        Check("обновление лаунчера: подменённый файл отклонён", refuses() && untouched(), files());
        served = body.Take(1000).ToArray();
        Check("обновление лаунчера: оборванный файл отклонён", refuses() && untouched(), files());
        served = body; var real = r.Version; r.Version = new Version(9, 9, 9);
        Check("обновление лаунчера: файл другой версии отклонён", refuses() && untouched(), files());
        r.Version = real;

        // Самое важное: у подмены верны и контрольная сумма, и номер версии, не хватает только подписи владельца ключа.
        foreach (var bad in new[] { bySomeoneElse, "", "не подпись", signature.Substring(4), Signer.Sign(before, secret, "пароль для проверки"), "<html>\n" + bySomeoneElse })
        {
            served_sig = bad;
            Check("подпись: отклонена " + bad.Substring(0, Math.Min(bad.Length, 12)).Trim(), Error(() => SelfUpdate.DownloadAsync(source, r, exe).GetAwaiter().GetResult()).Contains("подпись новой версии не подошла") && untouched(), files());
        }
        Check("подпись: в лаунчер вписан ключ, проверочный к нему не подходит", ReleaseSource.GitHub.Keys.Length > 0 && ReleaseSource.GitHub.Keys.All(k => Convert.FromBase64String(k).Length == 384) && !SelfUpdate.Signed(body, signature, ReleaseSource.GitHub.Keys));
        served_sig = signature; source.Keys = new string[0];
        Check("подпись: без ключей не ставится ничего", refuses() && untouched(), files());
        source.Keys = new[] { foreign };
        Check("подпись: ключ другой, выпуск не ставится", refuses() && untouched(), files());
        served_sig = signature + "\r\n" + bySomeoneElse;
        Check("подпись: при смене ключа подходит любая из двух строк", !refuses());
        source.Keys = new[] { open }; served_sig = signature + "\n"; reset();
        Check("подпись: ключ открывается только своим паролем", Throws(() => Signer.Sign(body, secret, "пароль для проверкИ")) && Throws(() => Signer.Sign(body, secret.Replace(secret.Substring(secret.Length - 20, 4), "AAAA"), "пароль для проверки")));
        Check("подпись: в файле ключа нет открытого текста", !secret.Contains(open.Substring(0, 40)));
        Check("подпись: сборка без ключа не подписывается", Signer.Knows(System.Text.Encoding.Unicode.GetBytes("x" + open + "y"), open) && !Signer.Knows(body, open));

        Func<string, int, string> update = (how, seconds) =>
        {
            reset(); File.WriteAllText(mode, how);
            SelfUpdate.CheckFolder(exe); SelfUpdate.DownloadAsync(source, r, exe).Wait();
            return Error(() => SelfUpdate.Replace(exe, r, TimeSpan.FromSeconds(seconds)));
        };
        var error = update("open", 30);
        Check("обновление лаунчера: новая версия на месте, прежняя пока цела", error == "" && File.ReadAllBytes(exe).SequenceEqual(body) && File.ReadAllBytes(SelfUpdate.OldFile(exe)).SequenceEqual(before) && File.ReadAllText(started).StartsWith(SelfUpdate.Flag + " "), error + files());
        Check("обновление лаунчера: второй раз то же не ставится", Error(() => SelfUpdate.Replace(exe, r, TimeSpan.FromSeconds(5))).Contains("уже обновлён") && File.ReadAllBytes(exe).SequenceEqual(body));
        SelfUpdate.CleanUpAsync(exe, 1).Wait();
        Check("обновление лаунчера: прежняя удалена, настройки целы", files() == clean && File.ReadAllText(Path.Combine(d, "settings.json")) == "мои", files());
        error = update("crash", 30);
        Check("обновление лаунчера: новая не запустилась, прежняя вернулась", error.Contains("не запустилась") && File.Exists(started) && untouched(), error + files());
        error = update("hang", 2);
        Check("обновление лаунчера: новая зависла, прежняя вернулась", error.Contains("вовремя") && untouched(), error + files());

        reset(); File.WriteAllText(mode, "open"); SelfUpdate.DownloadAsync(source, r, exe).Wait();
        using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read)) error = Error(() => SelfUpdate.Replace(exe, r, TimeSpan.FromSeconds(5)));
        Check("обновление лаунчера: занятый файл не тронут", error != "" && untouched(), error + files());

        // Папка без права записи: запрещаем создавать файлы самим себе и потом возвращаем как было.
        var info = new DirectoryInfo(d); var acl = info.GetAccessControl();
        var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User, System.Security.AccessControl.FileSystemRights.CreateFiles, System.Security.AccessControl.AccessControlType.Deny);
        acl.AddAccessRule(rule); info.SetAccessControl(acl);
        try { SelfUpdate.CheckFolder(exe); error = ""; } catch (UnauthorizedAccessException) { error = "нет прав"; } catch (Exception e) { error = e.ToString(); }
        acl.RemoveAccessRule(rule); info.SetAccessControl(acl);
        Check("обновление лаунчера: папка без права записи", error == "нет прав" && untouched(), error + files());
        server.Stop();
    }

    static void BigDownload(string dir)
    {
        var body = new Dictionary<string, byte[]>(); var random = new Random(5);
        for (var i = 0; i < 12; i++) { var b = new byte[i * 60000]; random.NextBytes(b); body["f" + i + ".img"] = b; }
        body[Launch.GameExe] = new byte[] { 1, 2, 3 };
        Func<byte[], string> md5 = b => { using (var m = System.Security.Cryptography.MD5.Create()) return BitConverter.ToString(m.ComputeHash(b)).Replace("-", ""); };
        var files = body.Select(f => new GameFile { Target = f.Key, UrlPath = f.Key, Type = "file", Hash = md5(f.Value), Size = f.Value.Length, Date = 1700000000 }).ToList();
        var port = new Random().Next(20000, 60000); var server = new System.Net.HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start();
        bool ranges = true, wrongRange = false; int cut = 0, active = 0, most = 0, resumed = 0, delay = 0; var gate = new object();
        var hits = new Dictionary<string, int>();
        System.Threading.Tasks.Task.Run(() =>
        {
            while (server.IsListening)
                try
                {
                    var c = server.GetContext();
                    System.Threading.Tasks.Task.Factory.StartNew(() =>
                    {
                        lock (gate) { active++; most = Math.Max(most, active); }
                        try
                        {
                            var name = Path.GetFileName(c.Request.Url.LocalPath); var b = body[name]; int from = 0, hit;
                            lock (gate) { hits.TryGetValue(name, out hit); hits[name] = ++hit; }
                            var range = c.Request.Headers["Range"];
                            if (range != null && ranges)
                            {
                                from = int.Parse(range.Substring(6).TrimEnd('-')); lock (gate) resumed++;
                                if (wrongRange) from = 0; // сервер ответил не с того места, о котором просили
                                c.Response.StatusCode = 206; c.Response.Headers["Content-Range"] = "bytes " + from + "-" + (b.Length - 1) + "/" + b.Length;
                            }
                            c.Response.ContentLength64 = b.Length - from;
                            for (var i = from; i < b.Length; i += 20000)
                            {
                                if (hit <= cut && i - from >= 40000) { System.Threading.Thread.Sleep(50); c.Response.Abort(); return; }
                                if (delay > 0) System.Threading.Thread.Sleep(delay);
                                c.Response.OutputStream.Write(b, i, Math.Min(20000, b.Length - i)); c.Response.OutputStream.Flush();
                            }
                            c.Response.Close();
                        }
                        catch (Exception) { }
                        finally { lock (gate) active--; }
                    }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
                }
                catch (Exception) { }
        });
        var url = "http://localhost:" + port + "/"; var size = files.Sum(f => f.Size); long seen = 0; var back = false;
        Func<string, Action<long>, string> load = (stage, also) => { seen = 0; back = false; return Error(() => GameUpdate.DownloadAsync(files, url, stage, n => { if (n < seen) back = true; seen = n; also(n); }).GetAwaiter().GetResult()); };
        Func<string, bool> all = stage => files.All(f => GameUpdate.IsStaged(stage, f)) && Directory.GetFiles(stage, "*.part").Length == 0;
        try
        {
            delay = 15; var s1 = Path.Combine(dir, "big1"); var error = load(s1, n => { });
            Check("загрузка: несколько потоков, все файлы целы", error == "" && all(s1) && seen == size && !back && most > 2 && most <= GameUpdate.Connections, error + " потоков " + most);
            delay = 0; cut = 1; hits.Clear(); var s2 = Path.Combine(dir, "big2"); error = load(s2, n => { });
            Check("загрузка: после обрыва продолжается с того же места", error == "" && all(s2) && seen == size && !back && resumed >= 8, error + " докачек " + resumed);
            hits.Clear(); wrongRange = true; var s3 = Path.Combine(dir, "big3"); error = load(s3, n => { });
            Check("загрузка: сервер ответил не с того места", error == "" && all(s3) && seen == size, error);
            hits.Clear(); wrongRange = false; ranges = false; var s4 = Path.Combine(dir, "big4"); error = load(s4, n => { });
            Check("загрузка: сервер без докачки", error == "" && all(s4) && seen == size, error);

            ranges = true; cut = 0; delay = 15; resumed = 0; var s5 = Path.Combine(dir, "big5"); error = load(s5, n => { if (n > size / 3) throw new OperationCanceledException(); });
            var started = GameUpdate.StartedSize(s5, files.Where(f => !GameUpdate.IsStaged(s5, f)));
            Check("загрузка: остановка сохраняет начатое", error != "" && !all(s5) && started > 0, error + " " + started);
            delay = 0; var left = files.Where(f => !GameUpdate.IsStaged(s5, f)).ToList(); var rest = left.Sum(f => f.Size); seen = 0;
            GameUpdate.DownloadAsync(left, url, s5, n => seen = n).GetAwaiter().GetResult();
            Check("загрузка: продолжение после остановки", all(s5) && seen == rest && resumed > 0, seen + " " + rest);

            // Лимит общий для всех соединений: 10 Мбит/с это 1,25 МБ в секунду.
            SpeedLimit.Set(10); var s7 = Path.Combine(dir, "big7"); var watch = System.Diagnostics.Stopwatch.StartNew(); error = load(s7, n => { }); var slow = watch.Elapsed.TotalSeconds; SpeedLimit.Set(0);
            Check("загрузка: лимит скорости", error == "" && all(s7) && slow > size / 1250000.0 - 0.3 && slow < size / 1250000.0 * 1.5 + 1, error + " " + slow + " с, байт " + size);
            SpeedLimit.Set(10); var s8 = Path.Combine(dir, "big8"); watch.Restart(); error = load(s8, n => { if (n > size / 5) SpeedLimit.Set(0); }); var changed = watch.Elapsed.TotalSeconds; SpeedLimit.Set(0);
            Check("загрузка: лимит снимается на ходу", error == "" && all(s8) && changed < slow * 0.7, changed + " из " + slow);

            // Недокачанный файл испортился на диске: сумма не сойдётся, и он скачается заново.
            var s6 = Path.Combine(dir, "big6"); Directory.CreateDirectory(s6); var last = files.Single(f => f.Target == "f11.img"); File.WriteAllBytes(Path.Combine(s6, last.Hash.ToLowerInvariant() + ".part"), new byte[50000]);
            error = load(s6, n => { }); Check("загрузка: испорченное начало скачано заново", error == "" && all(s6) && seen == size, error);

            var game = Path.Combine(dir, "новая игра"); Directory.CreateDirectory(game); var known = new Dictionary<string, string>(); var plan = GameUpdate.Check(files, game, known);
            File.WriteAllText(Path.Combine(dir, "r"), ""); // вместо папки файл, а последний файл игры занят
            using (File.Open(Path.Combine(s1, files.Last().Hash.ToLowerInvariant()), FileMode.Open, FileAccess.Read, FileShare.Read)) error = Error(() => GameUpdate.Install(plan, game, s1, Path.Combine(dir, "r"), known));
            Check("установка с нуля: сбой не оставляет игру наполовину", error != "" && Directory.GetFiles(game).Length == 0 && all(s1), error);
            GameUpdate.Install(plan, game, s1, Path.Combine(dir, "r"), known);
            Check("установка с нуля: всё на месте", Launch.HasGame(game) && body.All(f => File.ReadAllBytes(Path.Combine(game, f.Key)).SequenceEqual(f.Value)) && GameUpdate.Check(files, game, known).Download.Count == 0);
        }
        finally { server.Stop(); }

        var time = 0.0; var text = new DownloadText(100000000, () => time);
        var first = text.Next(0); time = 0.1; var early = text.Next(100000); time = 2; var soon = text.Next(5000000); time = 5; var later = text.Next(10000000); time = 40; text.Next(10000000); time = 45; var stuck = text.Next(10000000);
        Check("загрузка: строка о ходе", first == "0 из 100 МБ" && early == null && soon == "5 из 100 МБ" && later.Contains("16 Мбит/с") && later.Contains("осталось 1 мин") && stuck.Contains("жду ответа") && text.Next(100000000) == "100 из 100 МБ", first + "; " + soon + "; " + later + "; " + stuck);
        time = 0; text = new DownloadText(100000000000, () => time); text.Next(0); time = 5; var hours = text.Next(25000000); Check("загрузка: часы", hours.Contains("осталось 5 ч 34 мин"), hours);
    }

    static void MoonLoaderSetup(string dir)
    {
        string source = Path.Combine(dir, "старая"), game = Path.Combine(dir, "новая"), store = Path.Combine(dir, "архив"), zip = Path.Combine(dir, "ml.zip");
        Action<string, string, string> put = (root, name, text) => { var f = Path.Combine(root, name); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); };
        put(source, "gta_sa.exe", "игра"); Directory.CreateDirectory(game);
        Check("MoonLoader: в старой игре его нет", !MoonLoader.IsInstalled(source) && !MoonLoader.IsInstalled(null) && Throws(() => MoonLoader.CopyFrom(source, game)));
        put(source, "MoonLoader.asi", "asi"); put(source, "lua51.dll", "lua"); put(source, @"moonloader\a.lua", "скрипт"); put(source, @"moonloader\b.lua.disabled", "b"); put(source, @"moonloader\lib\x\y.lua", "y"); put(source, @"moonloader\config\a.ini", "старые"); put(source, @"moonloader\moonloader.log", "журнал");
        put(game, @"moonloader\config\a.ini", "мои"); int copied;
        using (File.Open(Path.Combine(source, @"moonloader\moonloader.log"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) copied = MoonLoader.CopyFrom(source, game);
        Check("MoonLoader: перенос со скриптами", copied == 5 && MoonLoader.IsInstalled(game) && File.ReadAllText(Path.Combine(game, @"moonloader\lib\x\y.lua")) == "y" && File.Exists(Path.Combine(game, @"moonloader\b.lua.disabled")) && !File.Exists(Path.Combine(game, @"moonloader\moonloader.log")) && !File.Exists(Path.Combine(game, "gta_sa.exe")), copied.ToString());
        Check("MoonLoader: своё не заменяется, старая игра цела", File.ReadAllText(Path.Combine(game, @"moonloader\config\a.ini")) == "мои" && Directory.GetFiles(source, "*", SearchOption.AllDirectories).Length == 8 && MoonLoader.CopyFrom(source, game) == 0);

        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            foreach (var name in new[] { "MoonLoader.asi", "lua51.dll", "bass.dll", "readme.txt", @"moonloader\lib\a.lua", "moonloader/lib/b.lua", @"moonloader\..\..\evil.txt", "../evil.txt" })
                using (var w = new StreamWriter(z.CreateEntry(name).Open())) w.Write(name);
        var port = new Random().Next(20000, 60000); var body = File.ReadAllBytes(zip); var server = new System.Net.HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start(); var requests = 0;
        System.Threading.Tasks.Task.Run(() => { while (server.IsListening) try { var c = server.GetContext(); requests++; c.Response.OutputStream.Write(body, 0, body.Length); c.Response.Close(); } catch (Exception) { } });
        Func<string, PluginRelease> release = sum => new PluginRelease { Version = "x", Url = "http://localhost:" + port + "/ml-1.zip", Size = body.Length, Sha256 = sum, FileName = "MoonLoader.asi" };
        var good = release(ModernCore.Sha256(zip)); var clean = Path.Combine(dir, "чистая"); Directory.CreateDirectory(clean); put(clean, "bass.dll", "своя");
        Check("MoonLoader: чужой архив отклонён", Throws(() => MoonLoader.DownloadAsync(release(new string('0', 64)), store).Wait()) && Directory.GetFiles(store).Length == 0 && Throws(() => MoonLoader.Install(good, clean, store)));
        MoonLoader.DownloadAsync(good, store).Wait(); var before = requests; MoonLoader.DownloadAsync(good, store).Wait(); server.Stop();
        MoonLoader.Install(good, clean, store);
        var got = Directory.GetFiles(clean, "*", SearchOption.AllDirectories).Select(f => f.Substring(clean.Length + 1)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
        Check("MoonLoader: из архива взято только нужное", string.Join(",", got) == @"bass.dll,lua51.dll,MoonLoader.asi,moonloader\lib\a.lua,moonloader\lib\b.lua" && File.ReadAllText(Path.Combine(clean, "bass.dll")) == "своя" && Directory.GetFiles(dir, "evil.txt", SearchOption.AllDirectories).Length == 0 && requests == before, string.Join(",", got));
    }

    static void ScriptLibraries(string dir)
    {
        Func<string, string> needs = code => { var r = Libraries.Parse(code); return string.Join(",", r.Needed) + "|" + string.Join(",", r.Optional); };
        Check("библиотеки: разные записи", needs("local a = require('one')\nlocal b=require \"two.three\"\nrequire[[four]]\nrequire ( 'one' )") == "one,two.three,four|", needs("require[[four]]"));
        Check("библиотеки: комментарии и тексты не считаются", needs("-- require('a')\n--[[ require('b')\nrequire('c') ]]\n--[==[ ]] require('d') ]==]\nprint(\"require('e')\", 'it\\'s require(\"f\")', [=[require('g')]=])\nrequire('h') -- require('i')") == "h|");
        Check("библиотеки: встроенные и собранные на ходу", needs("require 'ffi' require('inicfg') require('memory') require('jit.opt') require('lib.' .. name) require(name) x.require('no') local function require('y') end") == "|", needs("require('lib.' .. name)"));
        Check("библиотеки: необязательные", needs("local ok, m = pcall(require, 'soft')\nlocal ok2 = pcall(function() return require('soft2') end)\nrequire('hard')\npcall(require, 'hard')") == "hard|soft,soft2");
        Check("библиотеки: после pcall снова обязательные", needs("pcall(require, 'soft')\nrequire('hard')\npcall(function() local a = f(1, (2)) require('soft2') end)\nprint(require('hard2'))") == "hard,hard2|soft,soft2");
        Check("испорченный ответ сервера: понятная ошибка", new Action[] { () => ServerList.Parse("{\"query\": [ {\"number\": 1"), () => GameUpdate.Parse("{\"data\"", Graphics.Old), () => FileCheck.Compare("<html>", dir) }.All(x => Error(x).Contains("испорченный список") && Error(x).Length < 200));
        Check("библиотеки: оборванный код не ломает", needs("require('") == "|" && needs("require(") == "|" && needs("--[[ require('a')") == "|" && needs("require") == "|" && needs("") == "|");

        var ml = Path.Combine(dir, @"библиотеки\moonloader"); var lib = Path.Combine(ml, "lib"); Directory.CreateDirectory(ml);
        Action<string, string> put = (path, text) => { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, text); };
        put(Path.Combine(lib, "one.lua"), "1"); put(Path.Combine(lib, @"two\init.lua"), "2"); put(Path.Combine(lib, @"samp\events.lua"), "3"); put(Path.Combine(lib, "bin.dll"), "4"); put(Path.Combine(lib, "old.luac"), "5"); put(Path.Combine(ml, "near.lua"), "6"); Directory.CreateDirectory(Path.Combine(lib, "empty"));
        Check("библиотеки: найдены там же, где их ищет MoonLoader", new[] { "one", "two", "samp.events", "lib.samp.events", "bin", "bin.core", "old", "near", "lib/one" }.All(n => Libraries.Exists(n, ml)) && new[] { "samp", "empty", "none", "one.two" }.All(n => !Libraries.Exists(n, ml)));
        put(Path.Combine(ml, "s.lua"), "require('one') require('none') pcall(require, 'soft')"); var mod = Mods.Find(ml).Single(m => m.FileName == "s.lua");
        Check("библиотеки: видно у скрипта", mod.Missing.SequenceEqual(new[] { "none" }) && mod.MissingOptional.SequenceEqual(new[] { "soft" }) && mod.MissingText.Contains("none") && mod.OptionalText.Contains("soft"));

        var src = Path.Combine(dir, "скачанное"); var n1 = 0;
        Func<string[], string, string> zip = (names, title) =>
        {
            var path = Path.Combine(src, (++n1).ToString(), title); Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var z = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create)) foreach (var x in names) using (var w = new StreamWriter(z.CreateEntry(x).Open())) w.Write("return '" + x + "'");
            return path;
        };
        Func<string, string[], string> find = (path, missing) => { using (var s = Libraries.Source.Open(path)) return string.Join(";", Libraries.Find(s, missing).OrderBy(l => l.Name).Select(l => l.Name + ":" + string.Join(",", l.Files.Select(f => f.Value).OrderBy(f => f, StringComparer.Ordinal)))); };
        var none = new string[0]; string got;
        got = find(zip(new[] { "az-main/README.md", "az-main/az/init.lua", "az-main/az/core.lua" }, "az-main.zip"), none); Check("библиотека: архив GitHub с папкой внутри", got == @"az:az\core.lua,az\init.lua", got);
        got = find(zip(new[] { "az-main/init.lua", "az-main/sub/init.lua" }, "x.zip"), none); Check("библиотека: приписка -main убрана", got == @"az:az\init.lua,az\sub\init.lua", got);
        got = find(zip(new[] { "init.lua", "b.lua" }, "mylib (1).zip"), none); Check("библиотека: имя по архиву", got == @"mylib:mylib\b.lua,mylib\init.lua", got);
        got = find(zip(new[] { "SAMP.Lua-master/samp/events.lua", "SAMP.Lua-master/samp/events/core.lua", "SAMP.Lua-master/README.md" }, "s.zip"), new[] { "lib.samp.events" }); Check("библиотека: найдена по имени из скрипта", got == @"samp:samp\events.lua,samp\events\core.lua", got);
        got = find(zip(new[] { "moonloader/script.lua", "moonloader/lib/a.lua", "moonloader/lib/a/x.dll", "moonloader/lib/b/init.lua", "moonloader/config/c.ini" }, "pack.zip"), none); Check("библиотека: готовая папка lib", got == @"a:a.lua,a\x.dll;b:b\init.lua", got);
        got = find(zip(new[] { "k/init.lua", "k/lib/z.lua" }, "k.zip"), none); Check("библиотека: своя lib внутри библиотеки", got == @"k:k\init.lua,k\lib\z.lua", got);
        got = find(zip(new[] { "r/one.lua", "r/two.lua" }, "r.zip"), none); Check("библиотека: непонятный архив", got == "", got);
        got = find(zip(new[] { "r/fAwesome.lua", "r/example.lua" }, "r.zip"), new[] { "fawesome" }); Check("библиотека: регистр букв как в скрипте", got == "fawesome:fawesome.lua", got);
        got = find(zip(new[] { @"..\..\evil\init.lua", "../evil/init.lua", "C:/evil/init.lua", "ok/init.lua" }, "e.zip"), none); Check("библиотека: опасные пути в архиве пропущены", got == @"ok:ok\init.lua", got);
        var folder = Path.Combine(src, "az-main"); put(Path.Combine(folder, "init.lua"), "return 1"); put(Path.Combine(folder, "p.lua"), "require('deep')");
        Check("библиотека: папка и файл init.lua", find(folder, none) == @"az:az\init.lua,az\p.lua" && find(Path.Combine(folder, "init.lua"), none) == find(folder + "\\", none), find(folder, none));
        put(Path.Combine(src, "vk.lua"), "v2"); Check("библиотека: один файл", find(Path.Combine(src, "vk.lua"), none) == "vk:vk.lua");
        put(Path.Combine(src, "a.rar"), "x"); put(Path.Combine(src, "bad.zip"), "не архив"); Check("библиотека: не тот файл", Throws(() => Libraries.Source.Open(Path.Combine(src, "a.rar"))) && Throws(() => Libraries.Source.Open(Path.Combine(src, "bad.zip"))) && Throws(() => Libraries.Source.Open(Path.Combine(src, "нет"))) && Throws(() => Libraries.Source.Open(@"C:\")));

        var recycled = new List<string>(); Action<string> bin = p => { recycled.Add(Path.GetFileName(p)); File.Delete(p); };
        Func<string, string> install = path => { using (var s = Libraries.Source.Open(path)) using (var r = new Libraries.Prepared(s, Libraries.Find(s, none), ml)) { var state = r.New.Count + "/" + r.Same.Count + "/" + r.Different.Count; r.Install(r.New.Concat(r.Different), bin); return state + " " + string.Join(",", r.Missing(r.New.Concat(r.Different), ml)); } };
        got = install(folder); Check("библиотека: установлена, видно, чего не хватает ей самой", got == "1/0/0 deep" && File.ReadAllText(Path.Combine(lib, @"az\p.lua")) == "require('deep')" && Libraries.Exists("az", ml) && File.Exists(Path.Combine(folder, "init.lua")), got);
        got = install(folder); Check("библиотека: такая же уже стоит", got == "0/1/0 " && recycled.Count == 0, got);
        put(Path.Combine(lib, @"az\p.lua"), "моё"); put(Path.Combine(lib, @"az\extra.lua"), "лишний");
        using (var s = Libraries.Source.Open(folder)) using (var r = new Libraries.Prepared(s, Libraries.Find(s, none), ml)) Check("библиотека: без согласия ничего не меняется", r.Different.Count == 1 && File.ReadAllText(Path.Combine(lib, @"az\p.lua")) == "моё");
        got = install(folder); Check("библиотека: прежний файл в корзине, лишний остался", got == "0/0/1 deep" && recycled.SequenceEqual(new[] { "p.lua" }) && File.Exists(Path.Combine(lib, @"az\extra.lua")) && File.ReadAllText(Path.Combine(lib, @"az\p.lua")) == "require('deep')", got);
        Check("библиотека: временных папок не осталось", Directory.GetDirectories(ml).Single() == lib && Directory.GetFiles(dir, "*", SearchOption.AllDirectories).All(f => !f.Contains("evil")));
    }

    /// <summary>Библиотеки, которые лаунчер скачивает сам.</summary>
    static void KnownLibraries(string dir)
    {
        var all = LibraryRelease.All; var names = all.SelectMany(r => r.Names).ToList();
        Check("свои библиотеки: список без ошибок", names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count && all.Where(r => r.Files != null).SelectMany(r => r.Files).All(f => f.Url.StartsWith("https://") && f.Sha256.Length == 64 && f.Size > 0) && all.All(r => r.Needs.All(n => LibrarySetup.Find(n) != null)));
        Check("свои библиотеки: узнаются по имени", new[] { "lib.samp.events", "lib/mimgui", "fawesome6" }.All(n => LibrarySetup.Find(n) == LibraryRelease.Set) && LibrarySetup.Find("arizona-events").Title == "arizona-events" && new[] { "samp", "mimgui.new", "чужая", "" }.All(n => LibrarySetup.Find(n) == null));
        string root = Path.Combine(dir, "свои библиотеки"), ml = Path.Combine(root, "moonloader"), lib = Path.Combine(ml, "lib"); Directory.CreateDirectory(lib);
        Func<string[], string> plan = missing => string.Join(",", LibrarySetup.Plan(missing, ml).Select(r => r.Names[0]));
        Check("свои библиотеки: и то, что нужно им самим", plan(new[] { "arizona-events", "none" }) == "arizona-events,ADDONS", plan(new[] { "arizona-events", "none" }));
        File.WriteAllText(Path.Combine(lib, "vector3d.lua"), "1");
        Check("свои библиотеки: лишнего не берёт", plan(new[] { "arizona-events" }) == "arizona-events" && plan(new[] { "none" }) == "" && plan(new[] { "samp.events", "mimgui" }) == "ADDONS");

        var zip = Path.Combine(root, "a.zip");
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            foreach (var n in new[] { "kit/moonloader/lib/kit/init.lua", "kit/moonloader/lib/kit/part.lua", "kit/moonloader/lib/vector3d.lua" }) using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write(n);
        var bodies = new Dictionary<string, byte[]> { { "/a", File.ReadAllBytes(zip) }, { "/init.lua", new byte[] { 1 } }, { "/x.dll", new byte[] { 2, 3 } } };
        var port = new Random().Next(20000, 60000); var server = new System.Net.HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start();
        System.Threading.Tasks.Task.Run(() => { while (server.IsListening) try { var c = server.GetContext(); var b = bodies[c.Request.Url.AbsolutePath]; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } catch (Exception) { } });
        Func<string, string, PluginRelease> file = (url, name) => { var t = Path.Combine(root, "sum"); File.WriteAllBytes(t, bodies[url]); return new PluginRelease { Url = "http://localhost:" + port + url, FileName = name, Size = bodies[url].Length, Sha256 = ModernCore.Sha256(t) }; };
        var kit = new LibraryRelease { Title = "kit", Names = new[] { "kit", "vector3d" }, Files = new[] { file("/a", "archive.zip") } };
        var two = new LibraryRelease { Title = "Two", Names = new[] { "Two" }, Files = new[] { file("/init.lua", @"Two\init.lua"), file("/x.dll", @"Two\x.dll") } };
        var bad = new LibraryRelease { Title = "bad", Names = new[] { "kit" }, Files = new[] { file("/a", "archive.zip") } }; bad.Files[0].Sha256 = new string('0', 64);
        var n1 = 0; Func<LibraryRelease, string> load = r => LibrarySetup.DownloadAsync(r, Path.Combine(root, "загрузка" + ++n1)).GetAwaiter().GetResult();
        Check("свои библиотеки: чужой файл отклонён", Error(() => load(bad)).Contains("контрольной суммой"));
        var asked = new List<string>(); var recycled = new List<string>(); var answer = false; Action<string> bin = p => { recycled.Add(Path.GetFileName(p)); File.Delete(p); };
        Func<LibraryRelease, bool> install = r => LibrarySetup.Install(r, load(r), ml, t => { asked.Add(t); return answer; }, bin);
        Check("свои библиотеки: ставится из архива, рабочее не трогает", install(kit) && Libraries.Exists("kit", ml) && File.ReadAllText(Path.Combine(lib, "vector3d.lua")) == "1" && asked.Count == 0 && recycled.Count == 0);
        Check("свои библиотеки: ставится из нескольких файлов", install(two) && string.Join(",", Directory.GetFiles(Path.Combine(lib, "Two")).Select(Path.GetFileName)) == "init.lua,x.dll");
        File.Delete(Path.Combine(lib, @"kit\init.lua")); File.WriteAllText(Path.Combine(lib, @"kit\part.lua"), "моё");
        Check("свои библиотеки: без согласия не заменяет", !install(kit) && asked.SequenceEqual(new[] { "kit" }) && File.ReadAllText(Path.Combine(lib, @"kit\part.lua")) == "моё" && !Libraries.Exists("kit", ml)); answer = true;
        Check("свои библиотеки: с согласием чинит", install(kit) && recycled.SequenceEqual(new[] { "part.lua" }) && Libraries.Exists("kit", ml) && Directory.GetDirectories(ml).Single() == lib); server.Stop();
    }

    /// <summary>Набор MoonLoader с сервера проекта и запасной архив.</summary>
    static void ProjectModSet(string dir)
    {
        string root = Path.Combine(dir, "набор"), store = Path.Combine(root, "архив"); Directory.CreateDirectory(root);
        var bodies = new Dictionary<string, string> { { "MoonLoader.asi", "asi" }, { "lua51.dll", "lua" }, { "gta_sa.exe", "чужая" }, { "moonloader/auto.lua", "auto" }, { "moonloader/off.lua", "off" }, { "moonloader/lib/kit/init.lua", "kit" }, { "moonloader/lib/kit/part.lua", "part" }, { "moonloader/lib/one.lua", "one" }, { "moonloader/resource/f.ttf", "font" } };
        Func<string, string> md5 = text => { using (var h = System.Security.Cryptography.MD5.Create()) return string.Concat(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2"))); };
        Func<IEnumerable<string>, string, string> tree = null;
        tree = (paths, prefix) => "[" + string.Join(",", paths.Select(p => p.Substring(prefix.Length)).GroupBy(p => p.Split('/')[0]).Select(g => g.First().Contains("/")
            ? "{\"type\":\"dir\",\"name\":\"" + g.Key + "\",\"data\":" + tree(g.Select(p => prefix + p).ToList(), prefix + g.Key + "/") + "}"
            : "{\"type\":\"file\",\"name\":\"" + g.Key + "\",\"date_change\":1700000000,\"size\":" + System.Text.Encoding.UTF8.GetByteCount(bodies[prefix + g.Key]) + ",\"hash\":\"" + md5(bodies[prefix + g.Key]) + "\"}")) + "]";
        var json = "{\"data\":" + tree(bodies.Keys, "") + "}"; var asked = new List<string>(); var down = false;
        var spareZip = Path.Combine(root, "spare.zip");
        using (var z = System.IO.Compression.ZipFile.Open(spareZip, System.IO.Compression.ZipArchiveMode.Create)) foreach (var n in new[] { "MoonLoader.asi", "lua51.dll", "moonloader/lib/s.lua" }) using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write("запас");
        var port = new Random().Next(20000, 60000); var server = new System.Net.HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start();
        System.Threading.Tasks.Task.Run(() => { while (server.IsListening) try {
            var c = server.GetContext(); var path = c.Request.Url.AbsolutePath.Substring(1); lock (asked) asked.Add(path); byte[] b = null;
            if (path == "spare.zip") b = File.ReadAllBytes(spareZip); else if (!down) b = System.Text.Encoding.UTF8.GetBytes(path == "list" ? json : bodies[path.Substring(2)]);
            if (b == null) c.Response.StatusCode = 503; else c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } catch (Exception) { } });
        var url = "http://localhost:" + port + "/"; var project = new Project { Id = "p", Title = "Проект", ModListUrl = url + "list", ModFilesUrl = url + "f/" };
        var spare = new PluginRelease { Url = url + "spare.zip", Size = new FileInfo(spareZip).Length, Sha256 = ModernCore.Sha256(spareZip) };
        Func<string, string> game = name => { var g = Path.Combine(root, name); Directory.CreateDirectory(Path.Combine(g, @"moonloader\lib")); return g; };
        Func<string, string> all = g => string.Join(",", Directory.GetFiles(g, "*", SearchOption.AllDirectories).Select(f => f.Substring(g.Length + 1)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        string said = null; Func<string, string> setUp = g => ModSet.SetUpMoonLoaderAsync(project, g, store, spare, s => said = s).GetAwaiter().GetResult();

        var a = game("a"); File.WriteAllText(Path.Combine(a, "lua51.dll"), "своя"); File.WriteAllText(Path.Combine(a, @"moonloader\off.lua.disabled"), "выключен");
        var note = setUp(a);
        Check("набор: поставлен, своё и выключенное не тронуто, лишнее из списка не взято", note == "" && said != null && said.EndsWith("МБ") && MoonLoader.IsInstalled(a) && File.ReadAllText(Path.Combine(a, "lua51.dll")) == "своя" && all(a) == @"lua51.dll,MoonLoader.asi,moonloader\auto.lua,moonloader\lib\kit\init.lua,moonloader\lib\kit\part.lua,moonloader\lib\one.lua,moonloader\off.lua.disabled,moonloader\resource\f.ttf", note + all(a));
        Check("набор: временного не осталось, архив не скачивался", !Directory.Exists(Path.Combine(store, "p")) && !asked.Contains("spare.zip") && !asked.Contains("f/gta_sa.exe"));
        asked.Clear(); setUp(a); Check("набор: второй раз ничего не качает", asked.SequenceEqual(new[] { "list" }), string.Join(",", asked));

        var files = ModSet.Parse(json); var b1 = game("b"); Directory.CreateDirectory(Path.Combine(b1, @"moonloader\lib\kit")); File.WriteAllText(Path.Combine(b1, @"moonloader\lib\kit\init.lua"), "другая версия");
        Func<string[], string> libs = wanted => string.Join(",", ModSet.MissingLibraries(files, b1, wanted).Select(f => f.Target.Substring(11)));
        Check("набор: чужую рабочую библиотеку не дополняет, скрипты с библиотеками не ставит", libs(new[] { "one" }) == @"lib\one.lua,resource\f.ttf", libs(new[] { "one" }));
        Check("набор: сломанную дополняет", libs(new[] { "lib.kit.part" }) == @"lib\kit\part.lua,lib\one.lua,resource\f.ttf", libs(new[] { "lib.kit.part" }));
        ModSet.InstallAsync(project, ModSet.MissingLibraries(files, b1, new[] { "one" }), b1, store, s => { }).GetAwaiter().GetResult();
        Check("набор: библиотеки поставлены без самого MoonLoader", File.Exists(Path.Combine(b1, @"moonloader\lib\one.lua")) && !MoonLoader.IsInstalled(b1) && File.ReadAllText(Path.Combine(b1, @"moonloader\lib\kit\init.lua")) == "другая версия");

        down = true; var c1 = game("c"); note = setUp(c1);
        Check("набор: сервер не отвечает, взят архив", note.Contains("blast.hk") && all(c1) == @"lua51.dll,MoonLoader.asi,moonloader\lib\s.lua", note + all(c1)); server.Stop();
        Check("набор: чужой список отклонён", Throws(() => ModSet.Parse("{\"data\":[]}")) && Throws(() => ModSet.Parse("<html>")));
    }

    /// <summary>import, script_dependencies и script_moonloader.</summary>
    static void ScriptDirectives(string dir)
    {
        Func<string, string> read = code => { var r = Libraries.Parse(code); return string.Join(",", r.Imports) + "|" + string.Join(",", r.Dependencies) + "|" + r.MoonLoader; };
        Check("import и зависимости: разные записи", read("local a = import('one.lua')\nlocal b = import \"two\"\nscript_dependencies(\"SAMPFUNCS ^5.3\", 'SAMP.Lua')\nscript_moonloader(021)") == "one.lua,two|SAMPFUNCS ^5.3,SAMP.Lua|21", read("script_dependencies(\"SAMPFUNCS ^5.3\", 'SAMP.Lua')"));
        Check("import и зависимости: лишнее не считается", read("-- import('a')\nprint(\"import('b')\") x.import('c') local function import('d') end import(name) import('e' .. n) import('f', 'g') script_moonloader(v) script_dependencies() script_moonloader") == "f||0", read("import('f', 'g')"));

        var game = Path.Combine(dir, "игра с import"); var ml = Path.Combine(game, "moonloader"); Directory.CreateDirectory(Path.Combine(ml, "sub")); Action<string, string> put = (n, t) => File.WriteAllText(Path.Combine(ml, n), t);
        put("on.lua", ""); put("off.lua.disabled", ""); put("bin.luac", ""); put(@"sub\deep.lua", "");
        Func<string, string> problem = n => Libraries.ImportProblem(n, ml);
        Check("import: нужный скрипт есть", new[] { "on", "on.lua", "bin", "sub/deep", @"sub\deep.lua", @"C:\x\y.lua" }.All(n => problem(n) == null));
        Check("import: нет или выключен", problem("none.lua") == "none.lua" && problem("off.lua") == "off.lua (выключен)" && problem("off") == "off (выключен)");
        File.WriteAllText(Path.Combine(game, "CLEO.asi"), ""); 
        Check("зависимости: программы узнаются по файлу", Libraries.HasProgram("CLEO >=4", game) == true && Libraries.HasProgram("sampfuncs ^5.3", game) == false && Libraries.HasProgram("SA-MP", game) == false && Libraries.HasProgram("My Lib 1.0", game) == null);

        Check("версия MoonLoader: файла нет", MoonLoader.VersionOf(game) == 0);
        File.WriteAllBytes(Path.Combine(game, "MoonLoader.asi"), new byte[] { 0x4D, 0x5A, 0, 0xFF }.Concat(System.Text.Encoding.ASCII.GetBytes("x MoonLoader v.%03d MoonLoader v.026.5-beta loaded")).ToArray());
        Check("версия MoonLoader прочитана", MoonLoader.VersionOf(game) == 26 && MoonLoader.VersionOf(game) == 26);
        put("a.lua", "script_moonloader(027) import('off.lua') import('on.lua') script_dependencies('SAMPFUNCS ^5.3', 'CLEO', 'My Lib')"); put("b.lua", "script_moonloader(026)");
        var mods = Mods.Find(ml); var a = mods.Single(m => m.FileName == "a.lua"); var b = mods.Single(m => m.FileName == "b.lua");
        Check("скрипт: все предупреждения на месте", a.HasProblem && a.MissingText == "Не запустится, нужен MoonLoader 027 или новее, у вас 026\nМожет не заработать, нужен другой скрипт: off.lua (выключен)\nМожет не заработать, в игре нет: SAMPFUNCS ^5.3" && a.DependsText.EndsWith("SAMPFUNCS ^5.3, CLEO, My Lib"), a.MissingText);
        Check("скрипт: подходящая версия не ругается", !b.HasProblem && b.DependsText == "");
        var notified = 0; a.PropertyChanged += (s, e) => { if (e.PropertyName == "MissingText") notified++; };
        Mods.SetEnabled(mods.Single(m => m.FileName == "off.lua"), true); Mods.SetEnabled(mods.Single(m => m.FileName == "on.lua"), false); Mods.RecheckImports(mods, ml);
        Check("import: включение другого скрипта видно сразу", a.MissingImports.SequenceEqual(new[] { "on.lua (выключен)" }) && notified == 1, string.Join(",", a.MissingImports));
        File.WriteAllText(Path.Combine(game, "MoonLoader.asi"), "без версии"); Check("версия MoonLoader неизвестна: молчим", MoonLoader.VersionOf(game) == 0 && !Mods.Find(ml).Single(m => m.FileName == "a.lua").MissingText.Contains("MoonLoader"));
    }

    static void StartFromShortcut(string dir)
    {
        Project project; Server server; string nick; var line = QuickStart.Arguments(Project.All[0], Phoenix, "Test_Player");
        Check("ярлык: параметры туда и обратно", QuickStart.TryParse(line.Split(' '), out project, out server, out nick) && project == Project.All[0] && server.Host == Phoenix.Host && server.Port == Phoenix.Port && nick == "Test_Player", line);
        foreach (var bad in new[] { "--play", "--play arizona a.b 7777", "--play other a.b 7777 Test_Player", "--play arizona a.b 0 Test_Player", "--play arizona a.b 70000 Test_Player", "--play arizona -x 7777 Test_Player", "--play arizona a.b 7777 -x", "--play arizona a.b 7777 Test_Player -x", "play arizona a.b 7777 Test_Player" })
            Check("ярлык отклонён: " + bad, !QuickStart.TryParse(bad.Split(' '), out project, out server, out nick));
        Check("ярлык: плохой ник не записывается", Throws(() => QuickStart.Arguments(Project.All[0], Phoenix, "a b")));

        var home = Path.Combine(dir, "лаунчер с ярлыком"); var game = Path.Combine(home, @"game\arizona"); Directory.CreateDirectory(game);
        File.Copy(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "FakeGame.exe"), Path.Combine(game, Launch.GameExe));
        File.WriteAllText(Path.Combine(game, "ModernCore.asi"), "x"); File.WriteAllText(Path.Combine(game, "ModernCore.ini"), "[ModernCore]\r\nTelemetry=1\r\n");
        var settings = Path.Combine(home, "settings.json"); new Settings { Nick = "Other_Nick", Memory = 512 }.Save(settings); var saved = File.ReadAllText(settings);
        const string usual = @"%USERPROFILE%\Documents"; string said = null, asked = null; var answer = false;
        Func<string, bool> play = registered => QuickStart.Play(line.Split(' '), home, registered, dir, q => { asked = q; return answer; }, m => said = m);
        if (Launch.IsGameRunning()) { Console.WriteLine("      игра запущена, запуск с ярлыка не проверен"); return; }
        var ok = false; var got = RunFake(game, () => ok = play(usual));
        Check("ярлык: игра запущена с ником из ярлыка и настройками лаунчера", ok && said == null && got[0].Contains("-n Test_Player -mem 512") && got[0].Contains("-h " + Phoenix.Host), got[0] + said);
        if (Portable.WhyNot(home, Portable.RegisteredDocuments()) == null) Check("ярлык: пишет в profile", got[3] == Portable.DocumentsIn(home, Portable.RegisteredDocuments()), got[3]);
        Check("ярлык: отправка данных ModernCore отключена, настройки лаунчера не тронуты", File.ReadAllText(Path.Combine(game, "ModernCore.ini")).Contains("Telemetry=0") && File.ReadAllText(settings) == saved);
        File.Delete(Path.Combine(game, "started.txt"));
        Check("ярлык: отказ от записи в «Документы»", !play(@"D:\Documents") && asked.Contains("Документы") && said == null);
        using (FilesLock.TryTake(home)) Check("ярлык: пока меняются файлы, игра не запускается", !play(usual) && said.Contains("меняет файлы"));
        Check("ярлык: замок снят", !File.Exists(Path.Combine(home, "files.lock")) && !File.Exists(Path.Combine(game, "started.txt")));
    }

    static void Pings()
    {
        var real = ServerPing.Probe; var answers = new Queue<long?>(); var asked = 0;
        ServerPing.Probe = h => { asked++; return System.Threading.Tasks.Task.FromResult(answers.Dequeue()); };
        Func<long?[], long?> measure = a => { answers = new Queue<long?>(a); asked = 0; return ServerPing.MeasureAsync("a.b").Result; };
        Check("пинг: берётся средний ответ", measure(new long?[] { 70, 900, 72 }) == 72 && asked == 3);
        Check("пинг: потерянный ответ не мешает", measure(new long?[] { null, 80, 60 }) == 60 && measure(new long?[] { 50, null, null }) == 50);
        Check("пинг: молчащий сервер", measure(new long?[] { null, null, 5 }) == null && asked == 2);
        ServerPing.Probe = h => System.Threading.Tasks.Task.FromResult(h == "off" ? (long?)null : 42);
        var s = new Server { Host = "on" }; var off = new Server { Host = "off" }; var changed = new List<string>(); s.PropertyChanged += (o, e) => changed.Add(e.PropertyName);
        Check("пинг: до измерения пусто", s.PingText == "" && s.PingHint == "Пинг измеряется");
        ServerPing.MeasureAllAsync(new[] { s, off }).Wait();
        Check("пинг: подписи", s.PingText == "42 мс" && off.PingText == "—" && off.PingHint.Contains("не ответил") && changed.Contains("PingText"));
        var next = new Server(); next.CopyPing(null); next.CopyPing(new Server()); var empty = next.PingText; next.CopyPing(s);
        Check("пинг: прежний остаётся до нового", empty == "" && next.PingText == "42 мс");
        ServerPing.Probe = real;
    }

    static void OwnArguments(string dir)
    {
        var s = new Settings { Nick = "Test_Player" }; var usual = Launch.BuildArguments(Project.All[0], Phoenix, s);
        Check("свои параметры: по умолчанию пусто", s.ExtraArguments == "" && !usual.EndsWith(" "));
        foreach (var good in new[] { "", "  ", null, "--arz-renderer=auto", "-unsleep -l3", "-window_resolution 1600x900", "-mm_off\t--arz-frame-transport=cpu", "-cef_local_browser_url http://127.0.0.1:80/a_b" })
            Check("свои параметры приняты: " + good, ExtraArguments.Error(good) == null, ExtraArguments.Error(good));
        foreach (var bad in new[] { "unsleep", "-", "--", "---a", "-a\"b", "-a b\"", "-a & calc", "-a|b", "-a %PATH%", "-a <b", "-a=", "-a b c", "-a=b c", "-ключ", "-a значение", "-1", "-n Other_Nick", "-N Other_Nick", "--n Other", "-h 1.2.3.4", "--mem 512", "-CDN 1,1,1", "-rodina", "-z secret", "--z=secret", "-widescreen", "--offcef", "-a -a", "-a --A", new string('a', 401) })
            Check("свои параметры отклонены: " + (bad.Length > 40 ? "длинные" : bad), ExtraArguments.Error(bad) != null);
        Check("свои параметры: пароль не попадает в сообщение", !ExtraArguments.Error("-z secret").Contains("secret"));
        Check("свои параметры: опасные только с предупреждением", ExtraArguments.Error("--remote-debugging-port 9222") == null && ExtraArguments.Warning("-a --remote-debugging-port 9222") != null && ExtraArguments.Warning("-a b") == null && ExtraArguments.Warning(null) == null);

        s.ExtraArguments = " --arz-renderer=auto   -unsleep "; Check("свои параметры добавлены в конец", Launch.BuildArguments(Project.All[0], Phoenix, s) == usual + " --arz-renderer=auto -unsleep");
        s.ExtraArguments = "-a \"b"; Check("свои параметры с ошибкой в команду не попадают", Throws(() => Launch.BuildArguments(Project.All[0], Phoenix, s)));
        var file = Path.Combine(dir, "extra.json"); s.ExtraArguments = "-unsleep"; s.Save(file); var read = Settings.Load(file).ExtraArguments; File.WriteAllText(file, "{\"Nick\":\"Old_Player\"}");
        Check("свои параметры сохраняются, прежние настройки читаются", read == "-unsleep" && Settings.Load(file).ExtraArguments == "");
    }

    static void ModernCorePlugin(string dir)
    {
        var game = Path.Combine(dir, "игра с плагином"); Directory.CreateDirectory(game); var ini = Path.Combine(game, "ModernCore.ini");
        var store = Path.Combine(dir, "moderncore"); var source = Path.Combine(dir, "источник"); Directory.CreateDirectory(source);
        var official = PluginRelease.ModernCore;
        Check("ModernCore: официальный адрес и суммы", official.Url.StartsWith("https://github.com/xKumorio/ModernCore/releases/download/") && official.Sha256.Length == 64 && official.FileSha256.Length == 64);
        Check("ModernCore: по умолчанию его в игре нет", ModernCore.Installed(game).Count == 0);

        // Архив и сервер свои, настоящий плагин для проверок не нужен.
        var plugin = Path.Combine(source, "plugin"); File.WriteAllText(plugin, "плагин"); var zip = Path.Combine(source, "a.zip");
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, plugin, official.FileName);
        var port = new Random().Next(20000, 60000); var body = File.ReadAllBytes(zip);
        var server = new System.Net.HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start();
        System.Threading.Tasks.Task.Run(() =>
        {
            while (server.IsListening)
                try { var c = server.GetContext(); var b = body; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); }
                catch (Exception) { }
        });
        Func<string, string, PluginRelease> release = (zipSum, fileSum) => new PluginRelease { Url = "http://localhost:" + port + "/", Size = new FileInfo(zip).Length, Sha256 = zipSum, FileName = official.FileName, FileSha256 = fileSum };
        var good = release(ModernCore.Sha256(zip), ModernCore.Sha256(plugin)); var wrong = new string('0', 64);
        Func<PluginRelease, bool> download = r => !Throws(() => ModernCore.DownloadAsync(r, store).Wait());
        Check("ModernCore: чужой архив отклонён", !download(release(wrong, good.FileSha256)) && Directory.GetFiles(store).Length == 0);
        Check("ModernCore: чужой плагин в архиве отклонён", !download(release(good.Sha256, wrong)) && Directory.GetFiles(store).Length == 0);
        Check("ModernCore: без скачанного файла не включается", Throws(() => ModernCore.Enable(good, game, store)) && ModernCore.Installed(game).Count == 0);
        Check("ModernCore: скачан, лишних файлов нет", download(good) && ModernCore.IsDownloaded(good, store) && Directory.GetFiles(store).Length == 1);
        server.Stop();
        Check("ModernCore: нет сервера, скачанный файл цел", !download(good) && ModernCore.IsDownloaded(good, store));

        File.Delete(ini); ModernCore.Enable(good, game, store); ModernCore.Enable(good, game, store);
        Check("ModernCore: включён, отправка отключена", ModernCore.Installed(game).Count == 1 && Directory.GetFiles(game).Length == 2 && File.ReadAllText(ini) == "[ModernCore]\r\nTelemetry=0\r\n");
        ModernCore.Disable(good, game, store);
        Check("ModernCore: выключен, настройки остались", ModernCore.Installed(game).Count == 0 && File.Exists(ini) && Directory.GetFiles(store).Length == 1);
        File.WriteAllText(Path.Combine(game, "ModernCore nightly.asi"), "своя сборка"); File.WriteAllText(Path.Combine(game, "other.asi"), "другой плагин");
        Check("ModernCore: своя сборка замечена, другие плагины нет", ModernCore.Installed(game).Count == 1);
        ModernCore.Disable(good, game, store);
        Check("ModernCore: копия своей сборки сохранена", ModernCore.Installed(game).Count == 0 && File.Exists(Path.Combine(game, "other.asi")) && Directory.GetFiles(store, "*_my_*").Any(f => File.ReadAllText(f) == "своя сборка"));

        Check("ModernCore: Telemetry=1 заменяется", ModernCore.WithoutReports("; x\r\n[ModernCore]\r\nMaxFps=0\r\nTelemetry = 1\r\nLanguage=0\r\n") == "; x\r\n[ModernCore]\r\nMaxFps=0\r\nTelemetry=0\r\nLanguage=0\r\n");
        Check("ModernCore: строка добавляется", ModernCore.WithoutReports("[moderncore]\r\nMaxFps=0") == "[moderncore]\r\nTelemetry=0\r\nMaxFps=0" && ModernCore.WithoutReports("[ModernCore]") == "[ModernCore]\r\nTelemetry=0\r\n");
        Check("ModernCore: чужой раздел не считается", ModernCore.WithoutReports("[Other]\r\nTelemetry=0") == "[Other]\r\nTelemetry=0\r\n[ModernCore]\r\nTelemetry=0\r\n");
        var russian = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes("; Привет, И\r\n[ModernCore]\r\nTelemetry=1\r\n; конец\r\n")).ToArray();
        File.WriteAllBytes(ini, russian); ModernCore.TurnOffReports(game);
        Check("ModernCore: русский текст не испорчен", File.ReadAllBytes(ini).SequenceEqual(russian.Select((b, i) => i == Array.LastIndexOf(russian, (byte)'1') ? (byte)'0' : b)));
        var time = File.GetLastWriteTimeUtc(ini); ModernCore.TurnOffReports(game); Check("ModernCore: без нужды файл не переписывается", File.GetLastWriteTimeUtc(ini) == time);

        // То же чтение, что у самого плагина: системная функция Windows.
        var value = new System.Text.StringBuilder(16); GetPrivateProfileStringA("ModernCore", "Telemetry", "1", value, 16, ini);
        Check("ModernCore: Windows читает Telemetry=0", value.ToString() == "0", value.ToString());
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
    static extern uint GetPrivateProfileStringA(string section, string key, string fallback, System.Text.StringBuilder value, uint size, string file);

    static string Hash(string text)
    {
        using (var m = System.Security.Cryptography.MD5.Create())
            return BitConverter.ToString(m.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLower();
    }

    static string Variant(string name, string tag, string text)
    {
        return "{\"type\":\"file\",\"name\":\"" + name + "_" + tag + "\",\"size\":" + text.Length + ",\"hash\":\"" + Hash(text) + "\",\"install_as\":\"" + name + "\",\"variant_tag\":\"" + tag + "\"}";
    }

    static void OldAndNewGraphics(string dir)
    {
        var game = Path.Combine(dir, "графика"); var models = Path.Combine(game, "models"); Directory.CreateDirectory(models);
        var store = Path.Combine(dir, "textures"); Directory.CreateDirectory(store);
        string trees = Path.Combine(models, "trees.img"), weapons = Path.Combine(models, "weapons.img");
        var json = "{\"data\":[{\"type\":\"dir\",\"name\":\"models\",\"data\":[" + string.Join(",",
            Variant("trees.img", "default", "old trees"), Variant("trees.img", "future", "NEW trees!"), Variant("weapons.img", "default", "old weapons"), Variant("weapons.img", "future", "NEW weapons!"),
            "{\"name\":\"gta3.img\",\"size\":1,\"hash\":\"0\"}", Variant("..", "future", "x"), Variant("a\\\\b.img", "future", "x")) + "]}]}";
        var files = Graphics.Parse(json);
        Check("найдены варианты графики, опасные имена отброшены", files.Count == 4 && files[1].Target == @"models\trees.img" && files[1].UrlPath == "models/trees.img_future", string.Join(",", files.Select(f => f.UrlPath)));
        Check("адрес скачивания", Project.All[0].DownloadUrl + files[1].UrlPath == "https://arz-pc.react-group.tech/release/game/models/trees.img_future");

        File.WriteAllText(trees, "old trees"); File.WriteAllText(weapons, "old weapons");
        Check("стоит старая графика", Graphics.Installed(files, game) == Graphics.Old);
        Check("скачать нужно оба файла", Graphics.ToDownload(files, Graphics.New, game, store).Count == 2 && Graphics.ToDownload(files, Graphics.Old, game, store).Count == 0);
        Check("без скачанных файлов игра не меняется", Throws(() => Graphics.Install(files, Graphics.New, game, store)) && Graphics.Installed(files, game) == Graphics.Old);

        File.WriteAllText(Path.Combine(store, "trees.img_future"), "NEW trees!"); File.WriteAllText(Path.Combine(store, "weapons.img_future"), "NEW weapons!");
        Graphics.Install(files, Graphics.New, game, store);
        Check("новая графика установлена, лишних файлов нет", Graphics.Installed(files, game) == Graphics.New && Directory.GetFiles(models).Length == 2);
        Check("старая сохранена, качать её не нужно", Graphics.ToDownload(files, Graphics.Old, game, store).Count == 0);
        Graphics.Install(files, Graphics.Old, game, store);
        Check("старая графика вернулась", Graphics.Installed(files, game) == Graphics.Old);

        using (File.Open(weapons, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check("файл занят: ошибка", Throws(() => Graphics.Install(files, Graphics.New, game, store)));
        Check("после ошибки всё как было", Graphics.Installed(files, game) == Graphics.Old && Directory.GetFiles(models).Length == 2, string.Join(",", Directory.GetFiles(models)));

        File.WriteAllText(trees, "мод игрока");
        Check("свой мод не похож ни на один вариант", Graphics.Installed(files, game) == null);
        Graphics.Install(files, Graphics.New, game, store);
        Check("копия мода сохранена", Graphics.Installed(files, game) == Graphics.New && Directory.GetFiles(store, "trees.img_my_*").Any(f => File.ReadAllText(f) == "мод игрока"));

        // Скачивание проверяется на своём сервере внутри этого компьютера.
        var port = new Random().Next(20000, 60000); string weaponsText = "BAD weapons!", listText = json;
        var server = new System.Net.HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start();
        System.Threading.Tasks.Task.Run(() =>
        {
            while (server.IsListening)
                try
                {
                    var c = server.GetContext(); var name = Path.GetFileName(c.Request.Url.AbsolutePath);
                    var b = System.Text.Encoding.UTF8.GetBytes(name == "trees.img_future" ? "NEW trees!" : name == "weapons.img_future" ? weaponsText : name == "list.json" ? listText : "");
                    if (b.Length == 0) c.Response.StatusCode = 404; else c.Response.OutputStream.Write(b, 0, b.Length);
                    c.Response.Close();
                }
                catch (Exception) { }
        });
        var fresh = Path.Combine(dir, "textures2"); var future = files.Where(f => f.Tag == Graphics.New).ToList(); var url = "http://localhost:" + port + "/"; long seen = 0;
        Func<bool> download = () => !Throws(() => Graphics.DownloadAsync(future, url, fresh, n => seen = n).Wait());
        Check("повреждённый файл отклонён, целый остался", !download() && Directory.GetFiles(fresh).Select(Path.GetFileName).SequenceEqual(new[] { "trees.img_future" }));
        weaponsText = "NEW weapons! and more"; Check("слишком большой файл отклонён", !download());
        weaponsText = "NEW"; Check("недокачанный файл отклонён", !download());
        weaponsText = "NEW weapons!"; Check("скачивание с проверкой", download() && Directory.GetFiles(fresh).Length == 2 && seen == 22, seen.ToString());

        // Список файлов: последний удачный сохраняется и заменяет сервер, когда того нет.
        var saved = FileList.SavedPath(dir, Project.All[0]); FileList list = null;
        Func<bool> load = () => !Throws(() => list = FileList.LoadAsync(url + "list.json", saved).Result);
        Check("список получен и сохранён", load() && !list.Saved && list.Json == json && File.ReadAllText(saved) == json && Path.GetFileName(saved) == "files-arizona.json");
        listText = "<html>вход в Wi-Fi</html>";
        Check("вместо списка пришла страница: взят сохранённый", load() && list.Saved && list.Json == json && File.ReadAllText(saved) == json);
        listText = "{\"data\":[]}";
        Check("пустой список не заменяет сохранённый", load() && list.Saved && File.ReadAllText(saved) == json);
        server.Stop();
        Check("нет сервера: ошибка", !download());
        Check("нет сервера: взят сохранённый список", load() && list.Saved && Graphics.Parse(list.Json).Count == 4);
        File.WriteAllText(saved, "испорчен"); Check("сохранённый список испорчен: ошибка", !load());
        File.Delete(saved); Check("нет ни сервера, ни списка: ошибка", !load());
    }

    static string[] RunFake(string g, Action start)
    {
        var log = Path.Combine(g, "started.txt");
        File.Delete(log);
        start();
        for (var i = 0; i < 100 && !File.Exists(log); i++) Thread.Sleep(100);
        Thread.Sleep(300); // заглушка успевает закрыться
        return File.Exists(log) ? File.ReadAllLines(log) : new[] { "", "", "" };
    }

    static string Error(Action a) { try { a(); return ""; } catch (Exception e) { return e.Message; } }

    static void Dlls(string dir)
    {
        var g = Path.Combine(dir, "игра с DLL"); Directory.CreateDirectory(g);
        File.Copy(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "FakeGame.exe"), Path.Combine(g, Launch.GameExe));
        Check("загрузка DLL по умолчанию выключена", !new Settings().PreloadDlls);
        Check("«Не сворачивать игру» по умолчанию выключено", !new Settings().KeepWindow);
        Check("нет папки: нет DLL", Preload.Find(g).Count == 0);

        // Вместо модов берём копии безобидной системной библиотеки.
        var plugins = Path.Combine(g, Preload.FolderName); Directory.CreateDirectory(Path.Combine(plugins, "вложенная"));
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var x86 = Path.Combine(win, @"SysWOW64\version.dll");
        File.Copy(x86, Path.Combine(plugins, "b_мод.dll"));
        File.Copy(x86, Path.Combine(plugins, "A_mod.DLL"));
        File.Copy(x86, Path.Combine(plugins, "вложенная", "deep.dll"));
        File.WriteAllText(Path.Combine(plugins, "readme.txt"), "не DLL");
        var dlls = Preload.Find(g);
        Check("найдены только DLL из самой папки, по алфавиту", dlls.Select(Path.GetFileName).SequenceEqual(new[] { "A_mod.DLL", "b_мод.dll" }), string.Join(",", dlls));

        var args = Launch.BuildArguments(Project.All[0], Phoenix, new Settings { Nick = "Test_Player" });
        var got = RunFake(g, () => Preload.Start(g, args, dlls));
        Check("DLL загружены в игру до её начала", got[2].Equals("A_mod.DLL,b_мод.dll", StringComparison.OrdinalIgnoreCase), got[2]);
        Check("параметры и папка с DLL те же", got[0] == args && string.Equals(got[1], g, StringComparison.OrdinalIgnoreCase), got[0] + " | " + got[1]);
        got = RunFake(g, () => Launch.Start(g, args));
        Check("обычный запуск ничего не загружает", got[0] == args && got[2] == "", got[2]);

        File.Delete(Path.Combine(g, "started.txt"));
        var x64 = Path.Combine(plugins, "x64.dll"); File.Copy(Path.Combine(win, @"Sysnative\version.dll"), x64);
        var e = Error(() => Preload.Start(g, args, new[] { dlls[0], x64 }));
        Check("64-битная DLL отклонена", e.Contains("x64.dll не 32-битная"), e);
        var junk = Path.Combine(plugins, "junk.dll"); File.WriteAllText(junk, "не библиотека");
        Check("не DLL отклонена", !Preload.Is32BitDll(junk) && !Preload.Is32BitDll(Path.Combine(g, Launch.GameExe)));
        var broken = Path.Combine(plugins, "broken.dll"); File.WriteAllBytes(broken, File.ReadAllBytes(x86).Take(1024).ToArray());
        e = Error(() => Preload.Start(g, args, new[] { dlls[0], broken }));
        Check("повреждённая DLL даёт понятную ошибку", e.Contains("broken.dll не загрузилась"), e);
        Thread.Sleep(500);
        Check("после ошибки игра не запускается", !File.Exists(Path.Combine(g, "started.txt")));
    }

    // ---------- Вылеты. Все журналы ниже выдуманы ----------

    // ---------- Старая гильза ----------

    static byte[] Chunk(int id, params byte[][] parts)
    {
        var body = parts.SelectMany(p => p).ToArray();
        return BitConverter.GetBytes(id).Concat(BitConverter.GetBytes(body.Length)).Concat(new byte[] { 0xFF, 0xFF, 3, 0x18 }).Concat(body).ToArray();
    }

    static byte[] Picture(string name, int size, byte fill)
    {
        var data = new byte[88 + size]; data[0] = 9;
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(data, 8);
        for (var i = 88; i < data.Length; i++) data[i] = fill;
        return Chunk(0x15, Chunk(1, data), Chunk(3));
    }

    static byte[] Dictionary(params byte[][] pictures)
    {
        return Chunk(0x16, new[] { Chunk(1, BitConverter.GetBytes(pictures.Length)) }.Concat(pictures).Concat(new[] { Chunk(3) }).ToArray());
    }

    static void Casing(string dir)
    {
        var realKey = Particles.KeyPath; var realStore = OldCasing.Store; var root = @"Software\OpenLauncher tests " + Guid.NewGuid().ToString("N");
        var home = Path.Combine(dir, "гильза"); var game = Path.Combine(home, @"game\arizona"); var models = Path.Combine(game, "models"); Directory.CreateDirectory(models);
        Particles.KeyPath = root; OldCasing.Store = Path.Combine(home, OldCasing.StoreFolder);
        try
        {
            string live = Path.Combine(models, "effectsPC.txd"), oldSet = live + "_default", newSet = live + "_future";
            byte[] a = Picture("smoke", 50, 1), b = Picture("blood", 70, 2), extra = Picture("ghost", 30, 3);
            byte[] shell = Picture("gunshell", 400, 10), dust = Picture("collisionsmoke", 900, 11), dot = Picture("pixel", 16, 12);
            byte[] shell0 = Picture("GunShell", 100, 20), dust0 = Picture("collisionsmoke", 200, 21), dot0 = Picture("pixel", 16, 22);
            var official = Dictionary(a, dot, shell, b, dust, extra); var made = Dictionary(a, dot0, shell0, b, dust0, extra);
            var date = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            Action<byte[]> put = x => { File.WriteAllBytes(live, x); File.SetLastWriteTimeUtc(live, date); };
            Action clean = () => { if (Directory.Exists(OldCasing.Store)) Directory.Delete(OldCasing.Store, true); };
            Func<byte[], GameFile> entry = x => { var f = Path.Combine(home, "sum"); File.WriteAllBytes(f, x); return new GameFile { Target = OldCasing.Target, Hash = FileCheck.Md5(f), Size = x.Length, Date = 1577836800, Type = "file" }; };
            Func<byte[], bool> holds = x => File.ReadAllBytes(live).SequenceEqual(x) && Directory.GetFiles(models).Length == new[] { live, oldSet, newSet }.Count(File.Exists);
            var one = entry(official);
            File.WriteAllBytes(oldSet, Dictionary(dust0, a, shell0, dot0)); File.WriteAllBytes(newSet, Dictionary(shell, dust, dot, b));

            put(official);
            Check("гильза: галочка снята, официальный файл не тронут", OldCasing.Set(game, false, one) == null && holds(official) && !Directory.Exists(OldCasing.Store));
            Check("гильза: заменены только три картинки", OldCasing.Set(game, true, one) == null && holds(made));
            Check("гильза: второй раз ничего не меняется", OldCasing.Set(game, true, one) == null && holds(made));
            Check("гильза: замена узнаётся только под своей суммой", OldCasing.IsOurs(live, one.Hash) && !OldCasing.IsOurs(live, entry(made).Hash) && !OldCasing.IsOurs(oldSet, one.Hash));

            var known = new Dictionary<string, string>();
            foreach (var full in new[] { null, new FullCheck() })
                Check("гильза: " + (full == null ? "проверка" : "починка") + " не считает её ошибкой", GameUpdate.Check(new List<GameFile> { one }, game, known, full).Download.Count == 0);
            Check("гильза: и в игре официального лаунчера", FileCheck.Compare(CasingList(one), game).Ok);
            var next = entry(Dictionary(a, dot, shell, b, dust, extra, Picture("new", 10, 9)));
            var plan = GameUpdate.Check(new List<GameFile> { next }, game, known);
            Check("гильза: обновление находится, файл не принят за изменённый игроком", plan.Download.Count == 1 && plan.Own.Count == 0);

            var broken = (byte[])made.Clone(); broken[made.Length - 60] ^= 1; put(broken); // портим соседнюю картинку, размер прежний
            Check("гильза: повреждение рядом найдено", GameUpdate.Check(new List<GameFile> { one }, game, known, new FullCheck()).Download.Count == 1 && !FileCheck.Compare(CasingList(one), game).Ok);
            broken = Dictionary(a, dot0, Picture("GunShell", 100, 21), b, dust0, extra); put(broken);
            Check("гильза: повреждение самой гильзы найдено", GameUpdate.Check(new List<GameFile> { one }, game, known, new FullCheck()).Download.Count == 1);

            put(made); File.SetLastWriteTimeUtc(live, DateTime.UtcNow);
            Check("гильза: возврат байт в байт, с прежней датой", OldCasing.Set(game, false, one) == null && holds(official) && File.GetLastWriteTimeUtc(live) == date);
            clean(); put(made);
            Check("гильза: сделанная вручную узнаётся и возвращается без сохранённой копии", OldCasing.IsOurs(live, one.Hash) && OldCasing.Set(game, false, one) == null && holds(official) && File.GetLastWriteTimeUtc(live) == date);
            put(made); File.Delete(newSet);
            Check("гильза: вернуть нечем, файл не тронут", OldCasing.Set(game, false, one) != null && holds(made));

            put(official);
            Check("гильза: без _future хватает официальной суммы и сохранённой копии", OldCasing.Set(game, true, one) == null && holds(made) && OldCasing.Set(game, false, null) == null && holds(official));
            Check("гильза: без _future и списка файл не трогаем", OldCasing.Set(game, true, null) != null && holds(official));
            File.WriteAllBytes(newSet, Dictionary(shell, dust, dot, b));
            var mod = Dictionary(a, dot, Picture("gunshell", 400, 99), b, dust, extra); put(mod);
            Check("гильза: мод игрока не тронут", OldCasing.Set(game, true, one) != null && holds(mod) && OldCasing.Set(game, false, one) == null && holds(mod));

            foreach (var bad in new[] { new byte[0], new byte[] { 1, 2, 3 }, official.Take(official.Length - 5).ToArray(), official.Concat(new byte[4]).ToArray(), Dictionary(a, b), Dictionary(a, dot, shell, shell, dust) })
            {
                put(bad);
                Check("гильза: неизвестный файл на " + bad.Length + " байт не тронут", OldCasing.Set(game, true, one) != null && holds(bad) && OldCasing.Set(game, false, one) == null && holds(bad) && !OldCasing.IsOurs(live, one.Hash));
            }
            put(official); File.WriteAllBytes(oldSet, new byte[] { 5 });
            Check("гильза: испорчен старый набор, файл не тронут", OldCasing.Set(game, true, one) != null && holds(official));
            File.Delete(oldSet); var said = OldCasing.Set(game, true, one);
            Check("гильза: нет старого набора, причина понятна", said != null && said.Contains("effectsPC.txd_default") && holds(official));
            Check("гильза: снятой галочке он не нужен", OldCasing.Set(game, false, one) == null && holds(official));
            File.WriteAllBytes(oldSet, Dictionary(dust0, a, shell0, dot0));
            File.SetAttributes(live, FileAttributes.ReadOnly);
            Check("гильза: файл «только чтение» заменяется", OldCasing.Set(game, true, one) == null && holds(made));

            File.Delete(live); Check("гильза: нет самого файла, запуску это не мешает", OldCasing.Set(game, true, one) == null);
            put(official); Particles.TrySet(true);
            Check("гильза: Rodina не затрагивается", OldCasing.Update(Project.All[1], game, home) == null && holds(official));
            if (Launch.IsGameRunning()) { Check("гильза: пока запущена игра, файл не меняется", OldCasing.Update(Project.All[0], game, home) == null && holds(official)); return; }
            File.Copy(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "FakeGame.exe"), Path.Combine(game, Launch.GameExe));
            var start = new GameStart { Project = Project.All[0], Game = game, Arguments = "x", Dlls = new List<string>() };
            RunFake(game, () => { using (start.Run(home)) { } });
            Check("гильза: заменена перед запуском", start.CasingProblem == null && holds(made));
            if (Launch.IsGameRunning()) return;
            Particles.TrySet(false); File.Delete(Path.Combine(game, "started.txt"));
            RunFake(game, () => { using (start.Run(home)) { } });
            Check("гильза: возвращена перед запуском", start.CasingProblem == null && holds(official));
        }
        finally { Particles.KeyPath = realKey; OldCasing.Store = realStore; Registry.CurrentUser.DeleteSubKeyTree(root, false); }
    }

    static string CasingList(GameFile f)
    {
        return "{\"data\":[{\"type\":\"dir\",\"name\":\"models\",\"data\":[{\"type\":\"file\",\"name\":\"effectsPC.txd\",\"size\":" + f.Size + ",\"date_change\":1,\"hash\":\"" + f.Hash + "\"}]}]}";
    }

    static void OldParticles()
    {
        var real = Particles.KeyPath; var root = @"Software\OpenLauncher tests " + Guid.NewGuid().ToString("N"); // настройку игры проверки не трогают
        Particles.KeyPath = root + @"\cef\settings";
        try
        {
            Check("частицы: раздел игры", real == @"Software\ARIZONA GAMES\NG\cef\settings");
            Check("частицы: записи нет, значит новые, и чтение ничего не создаёт", !Particles.AreOld() && Registry.CurrentUser.OpenSubKey(root) == null);
            Check("частицы: старые записаны и прочитаны", Particles.TrySet(true) && Particles.AreOld());
            using (var key = Registry.CurrentUser.OpenSubKey(Particles.KeyPath, true))
            {
                Check("частицы: вид записи как у соседних настроек игры", key.GetValueKind("particles") == RegistryValueKind.Binary && ((byte[])key.GetValue("particles")).SequenceEqual(new byte[] { 0x30 }));
                key.SetValue("fogDistance", new byte[] { 0x38, 0x30, 0x30 }, RegistryValueKind.Binary);
                Check("частицы: новые", Particles.TrySet(false) && !Particles.AreOld() && ((byte[])key.GetValue("particles")).SequenceEqual(new byte[] { 0x31 }));
                Check("частицы: соседняя настройка цела", ((byte[])key.GetValue("fogDistance")).Length == 3);
                key.SetValue("particles", new byte[] { 0x30, 0 }, RegistryValueKind.Binary); var withZero = Particles.AreOld();
                key.SetValue("particles", "0"); var text = Particles.AreOld();
                key.DeleteValue("particles"); key.SetValue("particles", 0, RegistryValueKind.DWord);
                Check("частицы: понятны и другие виды записи", withZero && text && Particles.AreOld());
                key.SetValue("particles", new byte[0], RegistryValueKind.Binary);
                Check("частицы: пустая запись не считается выбором", !Particles.AreOld());
            }
            Check("частицы: только для Arizona", Particles.IsFor(Project.All[0]) && !Particles.IsFor(Project.All[1]));
        }
        finally { Particles.KeyPath = real; Registry.CurrentUser.DeleteSubKeyTree(root, false); }
    }

    static void CrashKinds()
    {
        var crash = new WindowsRecord { Module = "x.asi" };
        Func<uint?, WindowsRecord, bool, bool, EndKind> kind = CrashReader.KindOf;
        Check("вылет: обычный выход и закрытие Windows", new uint?[] { null, 0, 0x40010004, 0xC000013A, 0xC000026B }.All(c => kind(c, null, false, false) == EndKind.Normal));
        Check("вылет: диспетчер задач не считается вылетом", kind(1, null, false, false) == EndKind.Unclear && kind(0xFFFFFFFF, null, false, false) == EndKind.Unclear);
        Check("вылет: по коду, записи Windows и журналу", kind(0xC0000005, null, false, false) == EndKind.Crash && kind(3, null, false, false) == EndKind.Crash && kind(null, crash, false, false) == EndKind.Crash && kind(0, null, true, false) == EndKind.Crash && kind(1, null, true, false) == EndKind.Crash);
        Check("вылет: зависание", kind(0xCFFFFFFF, null, false, false) == EndKind.Hang && kind(1, new WindowsRecord { Hang = true }, false, false) == EndKind.Hang);
        Check("вылет: сбой уже после выхода не мешает", kind(0xC0000005, crash, false, true) == EndKind.Normal);

        var fields = new object[] { "gta_sa.exe", "0.0.0.0", "437101ca", "Bad.asi", "1.0", "0", "c0000005", "0x00012ab", 4660, 1UL, @"X:\g\gta_sa.exe", @"X:\g\Bad.asi" };
        var r = WindowsRecord.Parse(1000, fields, 4660);
        Check("запись Windows: поля", r != null && !r.Hang && r.Module == "Bad.asi" && r.Code == "c0000005" && r.Offset == "00012ab" && r.ModulePath == @"X:\g\Bad.asi");
        fields[8] = "0x1234"; Check("запись Windows: номер строкой", WindowsRecord.Parse(1000, fields, 4660) != null && WindowsRecord.Parse(1000, fields, 4661) == null);
        fields[0] = "other.exe"; Check("запись Windows: чужая программа и нехватка полей", WindowsRecord.Parse(1000, fields, 4660) == null && WindowsRecord.Parse(1000, new object[] { "gta_sa.exe" }, 1) == null);
        Check("запись Windows: зависание", WindowsRecord.Parse(1002, new object[] { "gta_sa.exe", "0.0.0.0", "1234", "1", "0", "x" }, 4660).Hang);
        Check("запись Windows: журнал читается", WindowsRecord.Find(new GameRun { ProcessId = 3, StartedTicks = DateTime.UtcNow.AddHours(-1).Ticks }) == null);
        Check("время через полночь", CrashReader.Before(new TimeSpan(0, 0, 5), new TimeSpan(23, 59, 58)) == 7 && CrashReader.Before(new TimeSpan(10, 0, 0), new TimeSpan(10, 0, 3)) == 0 && CrashReader.Length(TimeSpan.FromSeconds(3725)) == "1 ч 2 мин");
    }

    static void CrashReasons(string dir)
    {
        var game = Path.Combine(dir, "вылетевшая"); var scripts = Path.Combine(game, "moonloader"); Directory.CreateDirectory(Path.Combine(scripts, "lib"));
        foreach (var f in new[] { Launch.GameExe, "MoonLoader.asi", "Extra.asi", "own.asi", @"moonloader\lib\draw.dll" }) File.WriteAllText(Path.Combine(game, f), "x");
        Directory.CreateDirectory(Path.Combine(game, "preloading_plugins")); File.WriteAllText(Path.Combine(game, @"preloading_plugins\mine.dll"), "x");
        var official = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Launch.GameExe, "own.asi" };
        var ended = DateTime.UtcNow; var started = ended.AddMinutes(-5); var run = new GameRun { Project = "arizona", ProcessId = 7, StartedTicks = started.Ticks };
        Func<int, string> at = s => started.AddSeconds(s).ToLocalTime().ToString("HH:mm:ss");
        string ml = Path.Combine(scripts, "moonloader.log"), gl = Path.Combine(game, "!GAMELOG.txt"), path = @"X:\Игры\arizona\moonloader\";
        Func<string, int, string> load = (file, s) => "[" + at(s) + ".100000] (system)\tLoading script '" + path + file + "'...\r\n[" + at(s) + ".100000] (debug)\tNew script: 0A0000" + s + "\r\n";
        Func<string, int, string> loaded = (name, s) => "[" + at(s) + ".200000] (system)\t" + name + ": Loaded successfully.\r\n";
        var head = "[" + at(3) + ".000000] (system)\tSession started.\r\n[" + at(3) + ".000000] (debug)\tModule handle: 60EE0000\r\n\r\nMoonLoader v.026.5-beta loaded.\r\n";
        var good = head + load("one.lua", 10) + loaded("Первый", 10) + load("two.lua", 11) + loaded("two.lua", 11) + "[" + at(15) + ".000000] (system)\tInstalling post-load hooks...\r\n";
        Func<int, string, string, string, string> died = (s, name, address, error) => "[" + at(s) + ".000000] (error)\t" + name + ": " + path + "one.lua:12: " + error + "\r\nstack traceback:\r\n\t" + path + "one.lua:12: in function <x>\r\n[" + at(s) + ".000000] (error)\t" + name + ": Script died due to an error. (" + address + ")\r\n";
        Action<string, string> logs = (m, g) => { foreach (var p in new[] { ml, gl }) File.Delete(p); if (m != null) File.WriteAllText(ml, m, System.Text.Encoding.GetEncoding(1251)); if (g != null) File.WriteAllText(gl, g); };
        Func<string, string, WindowsRecord> windows = (module, full) => new WindowsRecord { Module = module, ModulePath = full, Code = "c0000005", Offset = "00012ab", Time = started.AddSeconds(295) };
        Func<uint?, WindowsRecord, CrashReport> read = (code, record) => CrashReader.Read(run, game, code, ended, record, official);
        var start = at(1) + " | [info] Start game (commit 0)\n" + at(2) + " | [info] Load crashlog\n" + at(2) + " | [info] Hook SetUnhandledExceptionFilter (0x1)\n" + at(2) + " | [info] Load ASI \"crashes.asi\" at 0x1\n" + at(4) + " | [info] AntiCrasher: vectored exception handler added\n";

        logs(good, start + at(299) + " | [info] ExitProcess intercepted, exit code 0\n");
        Check("разбор: обычный выход", read(0, null).Kind == EndKind.Normal && read(0xC0000005, null).Kind == EndKind.Normal);
        Func<uint?, int?, bool> worked = (code, minutes) => CrashReader.Read(run, game, code, minutes == null ? (DateTime?)null : started.AddMinutes(minutes.Value), null, official).Worked;
        Check("поработала: видно по коду выхода и по журналу", worked(0, 5) && worked(null, null) && worked(0xC0000005, 5));
        Check("поработала: закрыли слишком быстро", !worked(0, 2));
        logs(good, start); Check("поработала: вылет и неизвестный конец не считаются", !worked(0xC0000005, 5) && !worked(null, null) && !worked(1, 5));
        logs(good, start);
        var c = read(0xC0000005, null);
        Check("разбор: нет признаков, нет и виновника", c.Kind == EndKind.Crash && c.Who == CulpritKind.Unknown && c.Verdict.Contains("не удалось") && c.CanSkipScripts && c.Facts.Any(f => f.Contains("5 мин")), c.Verdict);
        logs(null, null); Check("разбор: журналов нет", read(0xC0000005, null).Who == CulpritKind.Unknown);

        logs(good + died(296, "Первый", "0A000010", "attempt to index global 'x' (a nil value)"), start);
        c = read(0xC0000005, windows("ntdll.dll", @"C:\Windows\System32\ntdll.dll"));
        Check("разбор: скрипт упал прямо перед вылетом", c.Who == CulpritKind.Script && c.Culprit == "one.lua" && c.Verdict.Contains("ероятно") && c.Facts.Any(f => f.Contains("attempt to index global 'x' (a nil value)")), c.Verdict + string.Join("|", c.Facts));
        logs(good + died(100, "Первый", "0A000010", "attempt to call a nil value"), start);
        c = read(0xC0000005, windows("gta_sa.exe", Path.Combine(game, Launch.GameExe)));
        Check("разбор: давняя ошибка скрипта не вина", c.Who == CulpritKind.Unknown && c.Facts.Any(f => f.Contains("one.lua") && f.Contains("3 мин до") && f.Contains("не роняет")), string.Join("|", c.Facts));
        logs(good + "[" + at(295) + ".000000] (error)\ttwo.lua: opcode '0AB1' call caused an unhandled exception\r\n", start);
        c = read(0xC0000005, windows("gta_sa.exe", "")); Check("разбор: ошибка при вызове функции игры", c.Culprit == "two.lua" && c.Who == CulpritKind.Script, c.Verdict);
        logs(head + load("one.lua", 10) + loaded("Первый", 10) + load("two.lua", 11), start);
        c = read(0xC0000005, null); Check("разбор: вылет во время загрузки скрипта", c.Culprit == "two.lua" && c.Facts.Any(f => f.Contains("не успел")), c.Verdict);
        logs(head + load("one.lua", 10) + died(10, "one.lua", "0A000010", "module 'x' not found") + load("two.lua", 11) + loaded("two.lua", 11), start);
        Check("разбор: незагрузившийся скрипт не вина", read(0xC0000005, windows("gta_sa.exe", "")).Who == CulpritKind.Unknown);

        logs(good, start);
        c = read(0xC0000005, windows("Extra.asi", Path.Combine(game, "Extra.asi"))); Check("разбор: чужой плагин", c.Who == CulpritKind.Plugin && c.Culprit == "Extra.asi" && c.Facts.Any(f => f.Contains("0xc0000005")), c.Verdict);
        Check("разбор: плагин самой игры не винится", read(0xC0000005, windows("own.asi", Path.Combine(game, "own.asi"))).Who == CulpritKind.Unknown);
        Check("разбор: без официального списка плагин не винится", CrashReader.Read(run, game, 0xC0000005, ended, windows("Extra.asi", Path.Combine(game, "Extra.asi")), null).Who == CulpritKind.Unknown);
        Check("разбор: библиотека скриптов", read(null, windows("draw.dll", Path.Combine(scripts, @"lib\draw.dll"))).Who == CulpritKind.Scripts && read(null, windows("MoonLoader.asi", "")).Who == CulpritKind.Scripts);
        Check("разбор: ModernCore, своя DLL и драйвер", read(null, windows("ModernCore(x).asi", "")).Who == CulpritKind.ModernCore && read(null, windows("mine.dll", Path.Combine(game, @"preloading_plugins\mine.dll"))).Who == CulpritKind.OwnDll && read(null, windows("nvd3dum.dll", @"C:\Windows\System32\nvd3dum.dll")).Who == CulpritKind.Driver);
        Check("разбор: системный файл не виноват", read(null, windows("ntdll.dll", @"C:\Windows\System32\ntdll.dll")).Who == CulpritKind.Unknown && read(null, windows("d3d9.dll", "")).Who == CulpritKind.Unknown);

        logs(good, start + at(297) + " | [error] Unhandled exception 0xC0000005\nntdll.dll+0x1234\nExtra.asi+0x20\n");
        c = read(1, null); Check("разбор: сбой в журнале игры", c.Kind == EndKind.Crash && c.Culprit == "Extra.asi", c.Kind + c.Verdict);
        logs(good, start + at(200) + " | [info] CEF server message: crash at casino\n"); Check("разбор: текст из интерфейса не сбой", read(0, null).Kind == EndKind.Normal);
        logs(good, start + at(100) + " | [error] Exception at 0x1\n" + at(299) + " | [info] ExitProcess intercepted, exit code 0\n"); Check("разбор: пережитый сбой не вылет", read(0, null).Kind == EndKind.Normal);

        // Так игра записывает вылет сама: сначала строка без имени файла, потом с именем.
        Func<string, string> own = module => at(297) + " | [info] Exception c0000005(0) at 0x123\n" + at(297) + " | [info] EAX: 0\tECX: 0\n" + at(297) + " | [info] Save last crash info to file crashlog/last_crash.json\n" + at(297) + " | [info] Find crash module: ; offset: 20\n" + at(297) + " | [info] Find crash module: " + module + "; offset: 20\n" + at(297) + " | [info] Send crash\n" + at(310) + " | [info] GAMELOG sent\n";
        logs(good, start + own("Extra.asi")); c = read(1, null);
        Check("разбор: отчёт игры называет плагин", c.Kind == EndKind.Crash && c.Culprit == "Extra.asi" && c.Facts.Any(f => f.Contains("0xc0000005") && f.Contains("0x20")) && c.Facts.Any(f => f.Contains("вылетела через 4 мин")), c.Verdict + string.Join("|", c.Facts));
        logs(good, start + string.Concat(Enumerable.Repeat(at(290) + " | [error] CFileLoader::LoadObject: rejected model 1 (x)\n", 300)) + own(Launch.GameExe)); c = read(null, null);
        Check("разбор: игра не загрузила свои данные", c.Who == CulpritKind.Unknown && c.Facts.Any(f => f.Contains("моделей: 300")) && c.Advice[0].Contains("ещё раз") && !c.Advice.Any(a => a.Contains("ModernCore")), string.Join("|", c.Facts.Concat(c.Advice)));
        File.WriteAllText(Path.Combine(game, "ModernCore.asi"), "x"); Check("разбор: совет про ModernCore, только если он стоит", read(null, null).Advice.Any(a => a.Contains("ModernCore")) && read(null, null).Who == CulpritKind.Unknown); File.Delete(Path.Combine(game, "ModernCore.asi"));
        logs(null, null); Directory.CreateDirectory(Path.Combine(game, "crashlog")); var brief = Path.Combine(game, @"crashlog\last_crash.json");
        Action<int, string> json = (s, played) => File.WriteAllText(brief, "{\"module_name\":\"Extra.asi\",\"module_offset\":\"0x00000020\",\"playtime\":\"" + played + "\",\"timestamp\":\"" + started.AddSeconds(s).ToString("yyyy-MM-ddTHH:mm:ss") + "Z\"}");
        json(290, "00:04:45"); c = read(null, null); Check("разбор: краткий отчёт игры без журнала", c.Kind == EndKind.Crash && c.Culprit == "Extra.asi", c.Kind + c.Verdict);
        json(290, "00:00:10"); Check("разбор: отчёт о другом запуске не подходит", read(null, null).Kind == EndKind.Normal);
        File.WriteAllText(brief, "{испорчено"); Check("разбор: испорченный отчёт не мешает", read(null, null).Kind == EndKind.Normal); File.Delete(brief);

        // Журнал остался от другого запуска.
        logs(good + died(296, "Первый", "0A000010", "attempt to call a nil value"), start); File.SetLastWriteTimeUtc(ml, started.AddMinutes(-1));
        Check("разбор: старый журнал не читается", read(0xC0000005, null).Who == CulpritKind.Unknown);
        File.SetLastWriteTimeUtc(ml, ended); run.NoScripts = true; c = read(0xC0000005, null);
        Check("разбор: вылет без скриптов", c.Who == CulpritKind.Unknown && !c.CanSkipScripts && c.Facts.Any(f => f.Contains("не в них"))); run.NoScripts = false;
        run.Shared = true; Check("разбор: общие журналы двух игр не читаются", read(0xC0000005, null).Who == CulpritKind.Unknown && read(0, null).Kind == EndKind.Normal); run.Shared = false;

        // Большой журнал читается с конца, личного в отчёте нет.
        logs(good + string.Concat(Enumerable.Repeat("[" + at(50) + ".000000] (script)\tПервый: спам в журнале\r\n", 60000)) + died(296, "two.lua", "0B000000", "Secret_Nick сказал: привет"), start);
        c = read(0xC0000005, null); Check("разбор: большой журнал", new FileInfo(ml).Length > 2000000 && c.Culprit == "two.lua", c.Verdict);
        var text = c.ToText("1.2.0", new[] { "Secret_Nick" });
        Check("отчёт: без ника, чата и путей", !text.Contains("Secret") && !text.Contains("привет") && !text.Contains(":\\") && text.Contains("two.lua") && text.Contains("1.2.0"), text);
        text = Privacy.Clean("Файл \"C:\\Users\\Кто То\\x.lua\" и \\\\srv\\a; Player_One, player_one2 " + Environment.UserName, new[] { "Player_One", "" });
        Check("отчёт: очистка", !text.Contains("Кто") && !text.Contains("srv") && !text.Contains("Player_One") && !text.Contains(Environment.UserName), text);
    }

    static void WithoutScripts(string dir)
    {
        var home = Path.Combine(dir, "без скриптов"); var game = Path.Combine(home, @"game\arizona"); Directory.CreateDirectory(Path.Combine(game, "moonloader"));
        File.WriteAllText(Path.Combine(game, Launch.GameExe), "x"); File.WriteAllText(Path.Combine(game, @"moonloader\a.lua"), "a");
        string asi = Path.Combine(game, "MoonLoader.asi"), off = asi + NoScripts.Hidden, journal = Path.Combine(home, NoScripts.FileName);
        Check("без скриптов: нет MoonLoader, понятная ошибка", Error(() => NoScripts.TurnOff(game, home)).Contains("нет MoonLoader") && !NoScripts.IsPending(home));
        File.WriteAllText(asi, "loader");
        NoScripts.TurnOff(game, home);
        Check("без скриптов: MoonLoader выключен, скрипты на месте", !File.Exists(asi) && File.Exists(off) && NoScripts.IsPending(home) && File.Exists(Path.Combine(game, @"moonloader\a.lua")));
        Check("без скриптов: всё возвращается", NoScripts.Restore(home) && File.ReadAllText(asi) == "loader" && !File.Exists(off) && !NoScripts.IsPending(home) && NoScripts.Restore(home));

        // Лаунчер выключился между записью и переименованием или сразу после него.
        NoScripts.TurnOff(game, home); File.Move(off, asi); Check("без скриптов: прервано до переименования", NoScripts.Restore(home) && File.Exists(asi));
        NoScripts.TurnOff(game, home); NoScripts.TurnOff(game, home); Check("без скриптов: дважды подряд", File.Exists(off) && NoScripts.Restore(home) && File.Exists(asi));
        NoScripts.TurnOff(game, home); File.WriteAllText(journal, "{испорчено"); NoScripts.Restore(home); NoScripts.RestoreLeft(game); Check("без скриптов: запись испорчена", File.Exists(asi) && !NoScripts.IsPending(home));
        NoScripts.TurnOff(game, home); File.Delete(journal); NoScripts.RestoreLeft(game); Check("без скриптов: запись пропала", File.Exists(asi) && !File.Exists(off));
        NoScripts.TurnOff(game, home); var moved = home + " 2"; Directory.Move(home, moved);
        Check("без скриптов: папка переехала", NoScripts.Restore(moved) && File.Exists(Path.Combine(moved, @"game\arizona\MoonLoader.asi"))); Directory.Move(moved, home);
        NoScripts.TurnOff(game, home); Directory.Move(game, game + "x"); Check("без скриптов: диск с игрой отключён, запись остаётся", !NoScripts.Restore(home) && NoScripts.IsPending(home));
        Directory.Move(game + "x", game); Check("без скриптов: диск вернулся", NoScripts.Restore(home) && File.Exists(asi));
        NoScripts.TurnOff(game, home); File.WriteAllText(asi, "new loader"); NoScripts.Restore(home);
        Check("без скриптов: поставленный заново не заменяется, прежний цел", File.ReadAllText(asi) == "new loader" && File.ReadAllText(asi + ".disabled") == "loader" && !File.Exists(off));
        using (new FileStream(asi, FileMode.Open, FileAccess.Read, FileShare.Read)) Check("без скриптов: занятый файл, запись убрана", Throws(() => NoScripts.TurnOff(game, home)) && !NoScripts.IsPending(home) && File.Exists(asi));
    }

    static void Reports()
    {
        var names = new List<string> { "Secret_Nick", "" };
        var details = ProblemReport.Details("1.6.0", "Arizona", true, "Не удалось обновить игру: нет файла C:\\Users\\Кто То\\a.txt", "", "сбой у Secret_Nick", names);
        Check("отчёт: без ников и путей", details.StartsWith("Open Launcher 1.6.0, Windows ") && details.Contains("Arizona, ru, portable") && details.Contains("Не удалось обновить игру") && details.Contains("Последний сбой лаунчера:") && !details.Contains("Кто То") && !details.Contains("Secret_Nick"), details);
        var empty = ProblemReport.Details("1.6.0", "Rodina", false, "", "", "", names); Check("отчёт: лишних строк нет", !empty.Contains("\n") && !empty.Contains("portable"), empty);
        var text = ProblemReport.Text(" Я Secret_Nick, лежит в D:\\Игра\r\nвторая ", "a```b", names);
        Check("отчёт: рассказ тоже очищен", !text.Contains("Secret_Nick") && !text.Contains("Игра") && text.Contains("\\<путь>") && text.Contains("вторая\r\n\r\n```\r\na\'\'\'b\r\n```"), text);
        Check("отчёт: заголовок", ProblemReport.Title("\r\n  Не грузит \r\nещё", names) == "Не грузит" && ProblemReport.Title(new string('а', 200), names).Length == 60 && ProblemReport.Title(new string('а', 58) + "\U0001F600 и ещё", names).Length == 59);
        bool whole; var url = ProblemReport.Url("a & b", "x=1&y #2\r\n", out whole);
        Check("отчёт: короткий целиком в ссылке", whole && url == ProblemReport.NewIssue + "?title=a%20%26%20b&body=x%3D1%26y%20%232%0D%0A", url);
        url = ProblemReport.Url(new string('я', 60), new string('я', 4000), out whole);
        Check("отчёт: длинный через буфер обмена", !whole && url.Length <= ProblemReport.MaxUrl && url.StartsWith(ProblemReport.NewIssue), url.Length + "");
    }

    static void OwnCrashLog(string dir)
    {
        var home = Path.Combine(dir, "сбой лаунчера"); Directory.CreateDirectory(home); new Settings { Nick = "Secret_Nick" }.Save(Path.Combine(home, "settings.json"));
        var ok = LauncherLog.Write(home, new Version(1, 2, 0), new IOException("нет файла C:\\Users\\Кто То\\a.txt для Secret_Nick"), DateTime.Now) && LauncherLog.Write(home, new Version(1, 2, 0), new InvalidOperationException("вторая"), DateTime.Now);
        var text = File.ReadAllText(Path.Combine(home, LauncherLog.FileName));
        Check("журнал сбоев лаунчера", ok && text.Contains("IOException") && text.Contains("вторая") && !text.Contains("Кто То") && !text.Contains("Secret_Nick"), text);
        var last = LauncherLog.Last(home); Check("журнал сбоев: последняя запись", last.Contains("вторая") && !last.Contains("IOException") && LauncherLog.Last(Path.Combine(home, "нет")) == "", last);
        Check("журнал сбоев: писать некуда", !LauncherLog.Write(Path.Combine(home, "нет"), new Version(1, 0), new Exception(), DateTime.Now));
    }

    /// <summary>То же, но с настоящими запусками заглушки.</summary>
    static void GameEnds(string dir)
    {
        if (Launch.IsGameRunning()) { Console.WriteLine("      игра запущена, завершение игры не проверено"); return; }
        var home = Path.Combine(dir, "лаунчер и вылеты"); var game = Path.Combine(home, @"game\arizona"); Directory.CreateDirectory(game);
        File.Copy(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "FakeGame.exe"), Path.Combine(game, Launch.GameExe)); File.WriteAllText(Path.Combine(game, "MoonLoader.asi"), "loader");
        Func<string, bool, GameStart> prepare = (plan, own) => { File.Delete(Path.Combine(game, "started.txt")); File.WriteAllText(Path.Combine(game, "exit.txt"), plan); return new GameStart { Project = Project.All[0], Game = game, Arguments = "x", Dlls = own ? new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "version.dll") } : new List<string>() }; };

        var start = prepare("300 C0000005", false); var process = start.Run(home);
        Check("конец игры: запись о запуске без личного", process != null && GameRun.Load(home).ProcessId == process.Id && !File.ReadAllText(Path.Combine(home, GameRun.FileName)).Contains(dir));
        using (var again = start.Record.Find()) Check("конец игры: игра находится по записи", again != null && again.Started == process.Started);
        var report = CrashReader.Judge(start.Record, process, home); process.Dispose();
        Check("конец игры: вылет замечен", report.Kind == EndKind.Crash && start.Record.Find() == null, report.Kind.ToString());
        start.Record.Forget(home); Check("конец игры: запись убрана", GameRun.Load(home) == null);
        start = prepare("100 0", true); using (process = start.Run(home)) Check("конец игры: обычный выход, запуск со своей DLL", CrashReader.Judge(start.Record, process, home).Kind == EndKind.Normal);

        TimeSpan shortWait = NoScripts.ShortWait; var window = NoScripts.HasWindow; var asi = Path.Combine(game, "MoonLoader.asi");
        try
        {
            NoScripts.ShortWait = TimeSpan.FromSeconds(1); NoScripts.HasWindow = () => true;
            start = prepare("4000 0", false);
            using (process = start.Run(home, true))
            {
                Check("без скриптов: во время запуска MoonLoader не виден", !File.Exists(asi) && start.Record.NoScripts);
                Check("без скриптов: вернулся, пока игра ещё работает", NoScripts.WaitAndRestore(home, process) && File.Exists(asi) && process.ExitCode == null);
                process.Wait(10000);
            }
            NoScripts.ShortWait = TimeSpan.FromSeconds(60);
            start = prepare("300 C0000005", false);
            using (process = start.Run(home, true)) Check("без скриптов: игра вылетела сразу, MoonLoader вернулся", NoScripts.WaitAndRestore(home, process) && File.Exists(asi) && process.ExitCode == 0xC0000005);
            start = prepare("100 0", false); start.Game = game; start.Dlls = new List<string> { Path.Combine(game, "exit.txt") };
            Check("без скриптов: игра не запустилась, MoonLoader вернулся", Throws(() => start.Run(home, true)) && File.Exists(asi) && !NoScripts.IsPending(home));
            NoScripts.TurnOff(game, home); start = prepare("100 0", false); using (process = start.Run(home)) Check("обычный запуск сначала возвращает MoonLoader", File.Exists(asi) && !NoScripts.IsPending(home));
            process = null;
        }
        finally { NoScripts.ShortWait = shortWait; NoScripts.HasWindow = window; }
        for (var i = 0; i < 50 && Launch.IsGameRunning(); i++) Thread.Sleep(100);
    }

    static void Live()
    {
        foreach (var p in Project.All)
        {
            var l = ServerList.Parse(Net.GetAsync(p.ServersUrl).Result);
            Check("живой список " + p.Title + ": " + l.Count, l.Count > 0);
            var all = Net.GetAsync(Project.AllServersUrl).Result;
            Check("живой общий список " + p.Title, all.Contains("\"experienceMultiplier\"") && ServerList.Parse(all, p.Id).Select(x => x.Host).SequenceEqual(l.Select(x => x.Host)));
            var variants = Graphics.Parse(Net.GetAsync(p.FilesUrl).Result);
            Console.WriteLine("      варианты графики " + p.Title + ": " + string.Join(", ", variants.Select(f => f.UrlPath)));
            Check("живые варианты графики " + p.Title, variants.Count(f => f.Tag == Graphics.Old) == variants.Count(f => f.Tag == Graphics.New) && (p.Id != "arizona" || variants.Count > 0));
            Check("живой список файлов " + p.Title, FileCheck.Compare(Net.GetAsync(p.FilesUrl).Result, @"Z:\нет такой папки").Checked > 100);
        }
        Console.WriteLine("      пинг " + Phoenix.Host + ": " + (ServerPing.MeasureAsync(Phoenix.Host).Result.ToString() ?? "") + " мс");
        Check("живой пинг: несуществующий адрес не ломает", ServerPing.MeasureAsync("нет-такого.invalid").Result == null);
        var some = GameUpdate.Parse(Net.GetAsync(Project.All[0].FilesUrl).Result, Graphics.Old); var stage = Path.Combine(Path.GetTempPath(), "open launcher " + Guid.NewGuid().ToString("N"));
        // Самые маленькие файлы, в том числе с пробелами и знаками в имени.
        var pick = some.Where(f => f.UrlPath.Contains("%")).OrderBy(f => f.Size).Take(4).Concat(some.OrderBy(f => f.Size).Where(f => f.Size > 0).Take(3)).GroupBy(f => f.Hash).Select(x => x.First()).ToList();
        try
        {
            GameUpdate.DownloadAsync(pick, Project.All[0].DownloadUrl, stage, n => { }).GetAwaiter().GetResult();
            Check("живое обновление: файлы скачаны и совпали (" + string.Join(", ", pick.Select(f => f.Target)) + ")", pick.All(f => GameUpdate.IsStaged(stage, f)));
        }
        catch (Exception e) { Check("живое обновление", false, e.GetBaseException().Message + " " + string.Join(", ", pick.Select(f => f.UrlPath + " " + f.Size))); }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        var plugin = Path.Combine(Path.GetTempPath(), "open launcher " + Guid.NewGuid().ToString("N"));
        try
        {
            var moon = Path.Combine(plugin, "moon"); MoonLoader.DownloadAsync(PluginRelease.MoonLoader, moon).Wait(); var moonGame = Path.Combine(plugin, "game"); Directory.CreateDirectory(moonGame); MoonLoader.Install(PluginRelease.MoonLoader, moonGame, moon);
            Check("живой MoonLoader " + PluginRelease.MoonLoader.Version + " скачан и распакован", ModernCore.Sha256(Path.Combine(moonGame, "MoonLoader.asi")) == PluginRelease.MoonLoader.FileSha256 && Preload.Is32BitDll(Path.Combine(moonGame, "MoonLoader.asi")) && Directory.GetFiles(moonGame, "*", SearchOption.AllDirectories).Length == 19);
            ModernCore.DownloadAsync(PluginRelease.ModernCore, plugin).Wait();
            Check("живой ModernCore " + PluginRelease.ModernCore.Version + " скачан и совпал", ModernCore.IsDownloaded(PluginRelease.ModernCore, plugin) && Preload.Is32BitDll(Path.Combine(plugin, PluginRelease.ModernCore.FileName)));
        }
        catch (Exception e) { Check("живой ModernCore скачан", false, e.GetBaseException().Message); }
        finally { if (Directory.Exists(plugin)) Directory.Delete(plugin, true); }
        var kits = Path.Combine(Path.GetTempPath(), "open launcher " + Guid.NewGuid().ToString("N"));
        foreach (var kit in LibraryRelease.All.Where(k => k.Files != null))
            try
            {
                var ml = Path.Combine(kits, kit.Title, "moonloader"); Directory.CreateDirectory(ml);
                LibrarySetup.Install(kit, LibrarySetup.DownloadAsync(kit, Path.Combine(kits, kit.Title, "загрузка")).GetAwaiter().GetResult(), ml, t => false, File.Delete);
                var files = Directory.GetFiles(ml, "*", SearchOption.AllDirectories);
                Check("живая библиотека " + kit.Title + " " + kit.Version, kit.Names.All(n => Libraries.Exists(n, ml)) && files.Where(f => f.EndsWith(".dll")).All(Preload.Is32BitDll), string.Join(", ", kit.Names.Where(n => !Libraries.Exists(n, ml))));
            }
            catch (Exception e) { Check("живая библиотека " + kit.Title, false, e.GetBaseException().Message); }
        // Оба набора качаются одновременно, так быстрее.
        var sets = Project.All.ToDictionary(p => p.Id, p => System.Threading.Tasks.Task.Run(() => { var target = Directory.CreateDirectory(Path.Combine(kits, "набор " + p.Id)).FullName; return ModSet.SetUpMoonLoaderAsync(p, target, Path.Combine(kits, "архив"), PluginRelease.MoonLoader, s => { }); }));
        foreach (var p in Project.All)
            try
            {
                var target = Path.Combine(kits, "набор " + p.Id);
                var said = sets[p.Id].GetAwaiter().GetResult();
                var ml = Path.Combine(target, "moonloader"); var absent = LibraryRelease.Set.Names.Where(n => !Libraries.Exists(n, ml)).ToList();
                Check("живой набор MoonLoader " + p.Title + ", файлов " + Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length, said == "" && absent.Count == 0 && MoonLoader.IsInstalled(target) && MoonLoader.VersionOf(target) == 26 && Preload.Is32BitDll(Path.Combine(target, "MoonLoader.asi")), said + string.Join(", ", absent));
            }
            catch (Exception e) { Check("живой набор MoonLoader " + p.Title, false, e.GetBaseException().Message); }
        if (Directory.Exists(kits)) Directory.Delete(kits, true);
        var game = Launch.FindGame(Project.All[0], Path.GetTempPath());
        Console.WriteLine("      игра: " + (game ?? "не найдена"));
        if (game == null) return;
        var w = System.Diagnostics.Stopwatch.StartNew();
        var r = FileCheck.Compare(Net.GetAsync(Project.All[0].FilesUrl).Result, game);
        Console.WriteLine("      файлов " + r.Checked + ", нет " + r.Missing.Count + ", отличается " + r.Changed.Count + ", секунд " + w.Elapsed.TotalSeconds.ToString("F1"));
        Console.WriteLine("      примеры: " + string.Join(", ", r.Missing.Concat(r.Changed).Take(8)));
    }
}
