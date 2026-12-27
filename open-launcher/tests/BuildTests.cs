// Проверки сборок, файла для друга и двух языков. Запускаются вместе с остальными, см. Tests.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenLauncher;

static partial class Tests
{
    static void Put(string root, string name, string text)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }

    /// <summary>Все файлы папки с содержимым и временем: по ней видно, изменилось ли хоть что-нибудь.</summary>
    static string Snapshot(string root)
    {
        return string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => f.Substring(root.Length) + "|" + FileCheck.Md5(f) + "|" + File.GetLastWriteTimeUtc(f).Ticks));
    }

    static string Item(string name, string text) { return "{\"type\":\"file\",\"name\":\"" + name + "\",\"size\":" + Encoding.UTF8.GetByteCount(text) + ",\"date_change\":1600000000,\"hash\":\"" + Hash(text) + "\"}"; }

    static void ListOfBuilds(string dir)
    {
        var home = Path.Combine(dir, "сборки"); var arizona = Project.All[0]; var rodina = Project.All[1];
        string main = Path.Combine(home, @"game\arizona"), second = Path.Combine(dir, @"другая игра");
        foreach (var g in new[] { main, second }) Put(g, Launch.GameExe, "игра");
        var list = Builds.List(home, arizona, main);
        Check("сборки: нынешняя игра в списке без записи", list.Count == 1 && list[0].Find(home) == main && !File.Exists(Path.Combine(home, Builds.FileName)));
        Check("сборки: нет игры, нет списка", Builds.List(home, arizona, null).Count == 0);
        list.Add(new GameBuild { Project = arizona.Id, Name = "Зимняя", Folder = Portable.ToSaved(second, home) });
        Builds.Save(home, arizona, list);
        Builds.Save(home, rodina, new List<GameBuild> { new GameBuild { Project = rodina.Id, Name = "Родина", Folder = @"game\rodina" } });
        list = Builds.List(home, arizona, second);
        Check("сборки: список сохраняется, у проектов свои", list.Count == 2 && Builds.IsAt(list[1], second, home) && !Builds.IsAt(list[0], second, home) && Builds.List(home, rodina, null).Single().Name == "Родина");
        Check("сборки: пропавшая папка не находится", Builds.List(home, rodina, null).Single().Find(home) == null);
        Check("сборки: название", Builds.Problem(list, "", null) != null && Builds.Problem(list, "зимняя", null) != null && Builds.Problem(list, "Зимняя", list[1]) == null && Builds.Problem(list, new string('я', 41), null) != null && Builds.Problem(list, "Чистая", null) == null);
        Check("сборки: свободное название", Builds.FreeName(list, "Зимняя") == "Зимняя 2" && Builds.FreeName(list, new string('я', 60)).Length == 40 && Builds.FreeName(list, " ").Length > 0);
        File.WriteAllText(Path.Combine(home, Builds.FileName), "{сломано");
        Check("сборки: испорченный список не мешает, копия остаётся", Builds.List(home, arizona, main).Count == 1 && File.Exists(Path.Combine(home, Builds.FileName + ".bad")));
        Check("сборки: у каждой своя запись о версиях", GameUpdate.InstalledPath(home, arizona, main) == GameUpdate.InstalledPath(home, arizona) && GameUpdate.InstalledPath(home, arizona, Path.Combine(home, @"builds\arizona-2")).EndsWith("installed-arizona-2.json") &&
            GameUpdate.InstalledPath(home, arizona, Path.Combine(home, @"builds\arizona-2.part")).EndsWith("installed-arizona-2.json"));
    }

    static void CopyOfBuild(string dir)
    {
        var home = Path.Combine(dir, "лаунчер"); var arizona = Project.All[0]; var game = Path.Combine(dir, @"основная\arizona");
        foreach (var f in new[] { Launch.GameExe, @"models\gta3.img", @"moonloader\my.lua", @"moonloader\config\my.ini", @"moonloader\off.lua.disabled", "!GAMELOG.txt", @"logs\old.log", @"moonloader\moonloader.log", @"crashlog\last_crash.json" }) Put(game, f, "исходный " + f);
        Directory.CreateDirectory(Path.Combine(game, @"mods\пустая"));
        File.SetLastWriteTimeUtc(Path.Combine(game, @"models\gta3.img"), new DateTime(2020, 5, 5, 0, 0, 0, DateTimeKind.Utc));
        File.SetAttributes(Path.Combine(game, @"models\gta3.img"), FileAttributes.ReadOnly);
        Directory.CreateDirectory(home);
        var before = Snapshot(game);

        var target = Builds.NewFolder(home, arizona);
        var plan = Builds.PlanCopy(game, home);
        long last = 0;
        Builds.Copy(plan, target + Builds.Unfinished, n => last = n);
        Check("копия: до готовности её не видно", !Directory.Exists(target) && last == plan.Size && plan.Size > 0);
        Builds.Finish(target + Builds.Unfinished, target);
        Check("копия: скрипты, настройки и пустые папки на месте", File.ReadAllText(Path.Combine(target, @"moonloader\config\my.ini")).EndsWith("my.ini") && File.Exists(Path.Combine(target, @"moonloader\off.lua.disabled")) && Directory.Exists(Path.Combine(target, @"mods\пустая")) && Launch.HasGame(target));
        Check("копия: журналы прошлых игр не копируются", new[] { "!GAMELOG.txt", @"logs\old.log", @"moonloader\moonloader.log", @"crashlog\last_crash.json" }.All(f => !File.Exists(Path.Combine(target, f))));
        Check("копия: время файлов прежнее, запись разрешена", File.GetLastWriteTimeUtc(Path.Combine(target, @"models\gta3.img")).Year == 2020 && (File.GetAttributes(Path.Combine(target, @"models\gta3.img")) & FileAttributes.ReadOnly) == 0);
        var part = Builds.PlanCopy(game, home, f => f == Launch.GameExe || f.StartsWith("models"));
        Check("копия: чистая игра без лишних файлов и папок", part.Files.Count == 2 && part.Folders.Single() == "models", string.Join(",", part.Folders));
        // Так пишут редакторы архивов и установщики модов: прямо в файл.
        using (var f = new FileStream(Path.Combine(target, @"models\gta3.img"), FileMode.Open, FileAccess.Write)) f.WriteByte(1);
        File.WriteAllText(Path.Combine(target, @"moonloader\my.lua"), "мод");
        Check("копия: изменения в ней не доходят до основной игры", Snapshot(game) == before);
        Check("копия: следующая получает другую папку", Builds.NewFolder(home, arizona) != target);

        var third = Builds.NewFolder(home, arizona) + Builds.Unfinished;
        var stopped = false;
        try { Builds.Copy(plan, third, n => { throw new OperationCanceledException(); }); } catch (OperationCanceledException) { stopped = true; }
        Check("копия: остановка срабатывает", stopped && Directory.Exists(third));
        var ready = Snapshot(target);
        Directory.CreateDirectory(Path.Combine(home, Builds.FolderName, "моё.part"));
        Builds.RemoveUnfinished(home);
        Check("копия: недоделанное убирается, готовое и чужое нет", !Directory.Exists(third) && Snapshot(target) == ready && Directory.Exists(Path.Combine(home, Builds.FolderName, "моё.part")));
        Check("копия: готовую сборку удалить нельзя", Throws(() => Builds.Discard(target)) && Launch.HasGame(target));
        Check("копия: поверх существующей не пишется", Throws(() => Builds.Copy(plan, target, n => { })) && Snapshot(target) == ready);
        Put(home + @"\builds\arizona-9.part", "x.txt", "");
        Check("копия: без gta_sa.exe готовой не становится", Throws(() => Builds.Finish(home + @"\builds\arizona-9.part", home + @"\builds\arizona-9")));
        Check("копия: лаунчер внутри игры и корень диска", Throws(() => Builds.PlanCopy(game, Path.Combine(game, "launcher"))) && Throws(() => Builds.PlanCopy(Path.GetPathRoot(dir), home)));
        File.SetAttributes(Path.Combine(game, @"models\gta3.img"), FileAttributes.Normal);

        // Сброс игры, рядом с которой лежит лаунчер, сборки не трогает.
        var plan2 = new ResetPlan { Game = home, Update = new UpdatePlan() };
        File.WriteAllText(Path.Combine(home, Builds.FileName), "[]");
        GameReset.Scan(plan2, new HashSet<string>(), home, "");
        Check("сброс не считает сборки лишними", plan2.Extras.Count == 0, string.Join(",", plan2.Extras.Select(e => e.Target)));
    }

    static void ShareRules()
    {
        foreach (var good in new[] { "my.asi", "MoonLoader.asi", "lua51.dll", @"moonloader\a.lua", @"moonloader\lib\mimgui\init.lua", @"moonloader\lib\x.dll", @"moonloader\resource\a.png", @"modloader\car\infernus.dff", @"modloader\car\handling.cfg", @"cleo\a.cs", @"models\gta3.img", @"data\handling.cfg", @"SAMPFUNCS\a.sf", "d3d9.dll", "ReShade.ini", "colorcycle.dat", "sampaux3.ttf", @"reshade-shaders\Shaders\a.fx", @"reshade-shaders\Textures\lut.png", @"realskybox\skyboxes.txd", @"mods\худ\hud.txd", @"moonloader\config\a.ini", @"SAMP\samp.img", @"fontcustom\a.ttf", @"data\timecyc.dat" })
            Check("в сборку можно: " + good, Share.IsAllowed(good));
        foreach (var bad in new[] { "x.exe", "gta_sa.exe", "samp.dll", "d3d11.dll", "dxgi.dll", "sa-mp-001.png", "other.dat", @"reshade-shaders\a.dll", @"reshade-shaders\a.addon", @"reshade-shaders\a.exe", @"mods\a.exe", @"mods\a.json", @"SAMP\chatlog.txt", @"moonloader\config\a.json", @"modloader\.data\config.ini", @"cef\a.ini", @"profile\a.ini", "a.lua", @"moonloader\config\a.lua", @"moonloader\Config\sub\a.lua", @"moonloader\data\a.json", @"moonloader\a.db", @"moonloader\a.txt", @"moonloader\note", @"moonloader\a.exe", @"moonloader\a.bat", @"modloader\.data\a.dat", @"cef\a.dll", @"..\a.asi", @"moonloader\..\..\a.lua", @"C:\a.asi", @"moonloader\a.lua:x.lua", @"moonloader\con.lua", @"moonloader\a.lua.", @"moonloader\ a.lua", @"moonloader\\a.lua", @"preloading_plugins\a.dll", @"profile\a.png", @"builds\a.png", "" })
            Check("в сборку нельзя: " + bad, !Share.IsAllowed(bad));
    }

    static void Sharing(string dir)
    {
        var game = Path.Combine(dir, @"поделиться\arizona"); var arizona = Project.All[0];
        var json = "{\"data\":[" + Item("gta_sa.exe", "игра") + "," + Item("samp.dll", "samp") + ",{\"name\":\"models\",\"data\":[" + Item("gta3.img", "официальный") + "]}]}";
        var files = new Dictionary<string, string>
        {
            { "gta_sa.exe", "игра" }, { "samp.dll", "samp" }, { @"models\gta3.img", "текстуры мода" }, { "MoonLoader.asi", "ml" }, { "lua51.dll", "lua" }, { "plugin.asi", "asi" }, { "plugin.ini", "password=1" },
            { @"moonloader\calc.lua", "print(1)" }, { @"moonloader\login.lua", "local cfg = { password = 'qwerty123' }" }, { @"moonloader\bot.lua", "send('123456789:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA')" },
            { @"moonloader\me.lua", "if name == 'Test_Player' then end" }, { @"moonloader\off.lua.disabled", "print(2)" }, { @"moonloader\config\login.ini", "password=СЕКРЕТ" }, { @"moonloader\config\save.lua", "СЕКРЕТ" }, { @"moonloader\db.json", "СЕКРЕТ" },
            { @"moonloader\lib\x.lua", "return {}" }, { @"modloader\машина\a.dff", "модель" }, { @"modloader\машина\a.txd", "текстура" }, { "sa-mp-000.png", "снимок" }
        };
        foreach (var f in files) Put(game, f.Key, f.Value);
        var before = Snapshot(game);
        var plan = Share.Plan(game, json, null, new Dictionary<string, string>(), new[] { "Test_Player", "", null });
        Func<string, ShareItem> item = t => plan.Items.FirstOrDefault(i => i.Title == t);
        Check("поделиться: обычный скрипт отмечен", item("calc.lua") != null && item("calc.lua").Chosen);
        Check("поделиться: пароль, ключ бота и ник не отмечены", new[] { "login.lua", "bot.lua", "me.lua" }.All(n => item(n) != null && !item(n).Chosen && item(n).Warning.Length > 0));
        Check("поделиться: настройки и выключенные скрипты не предлагаются", !plan.Items.SelectMany(i => i.Files).Any(f => f.Contains("config") || f.EndsWith(".ini") || f.EndsWith(".json") || f.Contains("off.lua") || f.EndsWith("000.png")) && plan.Skipped == 5, plan.Skipped + "");
        Check("поделиться: файлы самой игры только изменённые", item(@"models\gta3.img") != null && !plan.Items.SelectMany(i => i.Files).Any(f => f == "samp.dll" || f == "gta_sa.exe"));
        Check("поделиться: мод одной строкой, библиотеки одной строкой", item("машина").Files.Count == 2 && plan.Items.Single(i => i.Kind == ShareKind.Libraries).Files.Count == 3);

        var file = Path.Combine(dir, "Зимняя" + Share.Extension);
        Share.Write(plan, arizona, "Зимняя", file, n => { });
        Check("поделиться: игра не изменилась", Snapshot(game) == before && !File.Exists(file + ".part"));
        var all = new StringBuilder();
        using (var zip = ZipFile.OpenRead(file))
            foreach (var e in zip.Entries) { all.Append(e.FullName + "\n"); using (var r = new StreamReader(e.Open())) all.Append(r.ReadToEnd() + "\n"); }
        Check("поделиться: в файле нет личного", !Regex.IsMatch(all.ToString(), "СЕКРЕТ|qwerty123|123456789:|Test_Player|password|" + Regex.Escape(Environment.UserName), RegexOptions.IgnoreCase), all.ToString());
        Check("поделиться: остановка не оставляет половину файла", Throws(() => Share.Write(plan, arizona, "x", file + "2", n => { throw new OperationCanceledException(); })) && !File.Exists(file + "2") && !File.Exists(file + "2.part"));

        var shared = Share.Open(file);
        Check("файл друга читается", shared.Info.Name == "Зимняя" && shared.Info.Project == "arizona" && shared.Files.Count == 8 && shared.CodeCount == 5, shared.Files.Count + " " + shared.CodeCount);
        var fresh = Path.Combine(dir, @"друг\arizona-2.part"); Put(fresh, "gta_sa.exe", "игра"); Put(fresh, "samp.dll", "samp"); Put(fresh, @"models\gta3.img", "официальный");
        var names = GameUpdate.Names(json);
        Share.Place(shared, fresh, names, n => { });
        Check("файл друга ставится", File.ReadAllText(Path.Combine(fresh, @"models\gta3.img")) == "текстуры мода" && File.Exists(Path.Combine(fresh, @"moonloader\lib\x.lua")) && File.ReadAllText(Path.Combine(fresh, "samp.dll")) == "samp");
        Check("файл друга не ставится в готовую игру", Throws(() => Share.Place(shared, game, names, n => { })) && Snapshot(game) == before);

        // Испорченные и злые файлы.
        const string info = "{\"Format\":1,\"Project\":\"arizona\",\"Name\":\"x\"}";
        Func<string, string[], string> make = (about, entries) =>
        {
            var path = Path.Combine(dir, Guid.NewGuid().ToString("N") + Share.Extension);
            using (var to = new FileStream(path, FileMode.Create))
            using (var zip = new ZipArchive(to, ZipArchiveMode.Create))
            {
                if (about != null) using (var w = new StreamWriter(zip.CreateEntry("build.json").Open())) w.Write(about);
                foreach (var e in entries) using (var w = new StreamWriter(zip.CreateEntry(e).Open())) w.Write("x");
            }
            return path;
        };
        Check("файл друга: простой подходит", Share.Open(make(info, new[] { "files/moonloader/a.lua" })).Files.Single() == @"moonloader\a.lua");
        foreach (var bad in new[] { "files/../../evil.asi", "files/moonloader/../../evil.lua", "files/evil.exe", "evil.asi", @"files\evil.asi", "files//evil.asi", "files/C:/evil.asi", "files/moonloader/config/a.lua", "files/moonloader/a.json", "files/moonloader/", "files/gta_sa.exe" })
            Check("файл друга отклонён: " + bad, Throws(() => Share.Open(make(info, new[] { "files/moonloader/ok.lua", bad }))));
        Check("файл друга: один файл дважды", Throws(() => Share.Open(make(info, new[] { "files/moonloader/a.lua", "files/moonloader/A.lua" }))));
        foreach (var about in new[] { null, "", "{сломано", "[]", "{\"Format\":1,\"Project\":\"чужой\"}", "{\"Format\":99,\"Project\":\"arizona\"}" })
            Check("файл друга с описанием " + (about ?? "нет"), Throws(() => Share.Open(make(about, new[] { "files/moonloader/a.lua" }))));
        Check("файл друга пустой", Throws(() => Share.Open(make(info, new string[0]))));
        var junk = Path.Combine(dir, "junk" + Share.Extension); File.WriteAllText(junk, "не архив");
        Check("файл друга не архив", Error(() => Share.Open(junk)).Length > 0);
        var replace = Share.Open(make(info, new[] { "files/evil.asi" }));
        Check("файл друга не заменяет плагин самой игры", Throws(() => Share.Place(replace, fresh, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "evil.asi" }, n => { })) && !File.Exists(Path.Combine(fresh, "evil.asi")));
    }

    // ---------- Цвета и худ ----------

    static string CleanIni(string target, string text) { return Encoding.UTF8.GetString(ShareLook.Clean(target, Encoding.UTF8.GetBytes(text), new[] { "Test_Player" }, @"C:\Games\arizona")).Replace("\r\n", "|"); }

    static void ColoursFromSettings()
    {
        Check("цвета: берутся числа, цвета и худ", CleanIni(@"moonloader\config\my.ini", "[main]\nhpColor=0xFFAA00CC\nlogo_color=#ff8800\nhudScale=1.25\nradarX=-15\nshowHud=true\nrgb=255, 128, 0\nspeed=5\n") == "[main]|hpColor=0xFFAA00CC|logo_color=#ff8800|hudScale=1.25|radarX=-15|showHud=true|rgb=255, 128, 0|", CleanIni(@"moonloader\config\my.ini", "[main]\nhpColor=0xFFAA00CC\nlogo_color=#ff8800\nhudScale=1.25\nradarX=-15\nshowHud=true\nrgb=255, 128, 0\nspeed=5\n"));
        Check("цвета: раздел и имя файла тоже подсказка", CleanIni(@"moonloader\config\a.ini", "[colors]\nhp=4278190335\n[other]\nhp=5\n") == "[colors]|hp=4278190335|" && CleanIni(@"moonloader\config\ColorTD.ini", "r=1\ng=0.5\n") == "r=1|g=0.5|");
        const string secrets = "; пароль qwerty\n[main]\npassword=qwerty\npin=1234\npincode=1234\ncode_color=1234\nbankHud=4821\nhudPassword=1234\nnick=Test_Player\nhudText=привет\nhudOwner=Test_Player\ncolorToken=123456789:AAAA\nphone=89991234567\nhud_id=123456789012345\ncolorPath=C:\\Users\\x\nlastAlpha=1 ; пин 1234\n[Test_Player]\nhudX=5\n[accounts]\ncolor=1\n";
        Check("цвета: пароли, пины, ники и тексты остаются дома", CleanIni(@"moonloader\config\hud.ini", secrets) == "[main]|lastAlpha=1|", CleanIni(@"moonloader\config\hud.ini", secrets));
        Check("цвета: чужой файл без цветов не берётся", CleanIni(@"moonloader\config\farm.ini", "[main]\nwater=5\nenabled=true\n") == "" && CleanIni("plugin.ini", "password=1\nx=5") == "");
        Check("цвета: пределы движка не берутся", CleanIni("fastman92limitAdjuster_GTASA.ini", "[RADAR]\nRadar tiles=5\nhudX=5\n") == "");
        Check("цвета: небо берётся целиком, но не тексты", CleanIni("RealSkybox.SA.ini", "[Skybox]\nCloudsMultBrightness=1.5\nSkyboxSizeZ=0.4\nText=x\n") == "[Skybox]|CloudsMultBrightness=1.5|SkyboxSizeZ=0.4|");
        var preset = CleanIni("Зима.ini", "Techniques=LiftGammaGain@LiftGammaGain.fx,Monochrome@Monochrome.fx\nPreprocessorDefinitions=X=1\n[Monochrome.fx]\nMonochrome_preset=0\nColor=0.21,0.72,0.07\n");
        Check("цвета: пресет ReShade", preset == "Techniques=LiftGammaGain@LiftGammaGain.fx,Monochrome@Monochrome.fx|PreprocessorDefinitions=X=1|[Monochrome.fx]|Monochrome_preset=0|Color=0.21,0.72,0.07|", preset);
        var reShade = CleanIni("ReShade.ini", "[GENERAL]\nEffectSearchPaths=C:\\Games\\arizona\\reshade-shaders\\Shaders\nPresetPath=.\\Зима.ini\nTextureSearchPaths=D:\\Мои файлы\\x\nIntermediateCachePath=C:\\Users\\Кто-то\\AppData\\Local\\Temp\n[SCREENSHOT]\nSavePath=.\\\n[OVERLAY]\nTutorialProgress=4\n");
        Check("цвета: ReShade без путей на диске", reShade == "[GENERAL]|EffectSearchPaths=.\\reshade-shaders\\Shaders|PresetPath=.\\Зима.ini|[OVERLAY]|TutorialProgress=4|", reShade);
        var old = ShareLook.Clean("ReShade.ini", Encoding.GetEncoding(1251).GetBytes("[GENERAL]\nPresetPath=.\\Зима.ini\n"), new string[0], null);
        Check("цвета: кодировка файла сохраняется", Encoding.GetEncoding(1251).GetString(old).Contains("Зима.ini"));
        Check("цвета: повторная очистка ничего не меняет", CleanIni("ReShade.ini", reShade.Replace("|", "\r\n")) == reShade && CleanIni("Зима.ini", preset.Replace("|", "\r\n")) == preset);
        Check("цвета: странные файлы не мешают", CleanIni("a.ini", "") == "" && CleanIni("hud.ini", "=5\n[\n]\n[x\nhud\n") == "" && ShareLook.Clean("hud.ini", new byte[ShareLook.MostBytes + 1], new string[0], null).Length == 0);
    }

    static void SharingLook(string dir)
    {
        var game = Path.Combine(dir, @"цветная\arizona");
        var json = "{\"data\":[" + Item("gta_sa.exe", "игра") + "," + Item("RealSkybox.SA.ini", "[Skybox]\nSkyboxSizeZ=1").Replace("\"file\"", "\"res\"") + "," + Item("sampaux3.ttf", "шрифт").Replace("\"file\"", "\"res\"") +
            ",{\"name\":\"data\",\"data\":[" + Item("timecyc.dat", "цвета") + "," + Item("carcols.dat", "машины") + "]},{\"name\":\"realskybox\",\"data\":[" + Item("skyboxes.txd", "небо") + "," + Item("skyboxes.dat", "список") + "]}]}";
        var files = new Dictionary<string, string>
        {
            { "gta_sa.exe", "игра" }, { "RealSkybox.SA.ini", "[Skybox]\nSkyboxSizeZ=0.5" }, { "sampaux3.ttf", "другой шрифт" }, { @"data\timecyc.dat", "чёрно-белые" }, { @"data\carcols.dat", "свои машины" }, { @"realskybox\skyboxes.txd", "серое" }, { @"realskybox\skyboxes.dat", "серый" },
            { "d3d9.dll", "не решейд" }, { "ReShade.ini", "[GENERAL]\nPresetPath=.\\bw.ini\n[SCREENSHOT]\nSavePath=C:\\СЕКРЕТ" }, { "bw.ini", "Techniques=Monochrome@Monochrome.fx\n" }, { @"reshade-shaders\Shaders\Monochrome.fx", "шейдер" }, { @"reshade-shaders\Textures\lut.png", "lut" },
            { @"mods\худ\hud.txd", "худ" }, { @"mods\худ\readme.txt", "сделал Test_Player" }, { @"moonloader\config\ColorTD.ini", "[logo]\nr=10\npassword=СЕКРЕТ\n" }, { @"moonloader\config\login.ini", "password=СЕКРЕТ" }, { @"moonloader\hud.lua", "print(1)" }
        };
        foreach (var f in files) Put(game, f.Key, f.Value);
        var before = Snapshot(game);
        var plan = Share.Plan(game, json, null, new Dictionary<string, string>(), new[] { "Test_Player" });
        Func<string, ShareItem> item = t => plan.Items.FirstOrDefault(i => i.Title == t);
        Check("худ и цвета: всё нужное отмечено", new[] { "ReShade.ini", "bw.ini", "RealSkybox.SA.ini", "sampaux3.ttf", @"data\timecyc.dat", @"realskybox\skyboxes.txd", @"realskybox\skyboxes.dat", "reshade-shaders", "худ", @"moonloader\config\ColorTD.ini" }.All(t => item(t) != null && item(t).Chosen), string.Join(",", plan.Items.Select(i => i.Title)));
        Check("худ и цвета: незнакомая d3d9.dll и текст с ником не отмечены", !item("d3d9.dll").Chosen && item("d3d9.dll").Warning.Length > 0 && !item(@"mods\худ\readme.txt").Chosen);
        Check("худ и цвета: настройки входа и чужие .dat остаются дома", !plan.Items.SelectMany(i => i.Files).Any(f => f.EndsWith("login.ini") || f.EndsWith("carcols.dat")));
        item("d3d9.dll").Chosen = true;
        var file = Path.Combine(dir, "цветная" + Share.Extension);
        Share.Write(plan, Project.All[0], "Чёрно-белая", file, n => { });
        var all = new StringBuilder();
        using (var zip = ZipFile.OpenRead(file)) foreach (var e in zip.Entries) using (var r = new StreamReader(e.Open())) all.Append(e.FullName + "\n" + r.ReadToEnd() + "\n");
        Check("худ и цвета: в файле нет личного", !Regex.IsMatch(all.ToString(), "СЕКРЕТ|password|Test_Player|SavePath", RegexOptions.IgnoreCase) && Snapshot(game) == before, all.ToString());

        var shared = Share.Open(file);
        Check("худ и цвета: получатель видит программы", shared.Programs.SequenceEqual(new[] { "d3d9.dll" }), string.Join(",", shared.Programs));
        var fresh = Path.Combine(dir, @"друг цветной\arizona-2.part");
        foreach (var f in new Dictionary<string, string> { { "gta_sa.exe", "игра" }, { @"data\timecyc.dat", "цвета" }, { "RealSkybox.SA.ini", "[Skybox]\nSkyboxSizeZ=1" }, { "sampaux3.ttf", "шрифт" } }) Put(fresh, f.Key, f.Value);
        Share.Place(shared, fresh, GameUpdate.Names(json), n => { });
        Check("худ и цвета: у друга всё на месте", File.ReadAllText(Path.Combine(fresh, @"data\timecyc.dat")) == "чёрно-белые" && File.ReadAllText(Path.Combine(fresh, "RealSkybox.SA.ini")).Contains("SkyboxSizeZ=0.5") && File.ReadAllText(Path.Combine(fresh, "sampaux3.ttf")) == "другой шрифт" &&
            File.ReadAllText(Path.Combine(fresh, @"moonloader\config\ColorTD.ini")) == "[logo]\r\nr=10\r\n" && File.Exists(Path.Combine(fresh, @"reshade-shaders\Shaders\Monochrome.fx")) && File.Exists(Path.Combine(fresh, @"mods\худ\hud.txd")));

        // Злой файл: настройки, которые честный лаунчер не отправил бы.
        var evil = Path.Combine(dir, "злая" + Share.Extension);
        using (var to = new FileStream(evil, FileMode.Create))
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create))
            foreach (var e in new Dictionary<string, string> { { "build.json", "{\"Format\":1,\"Project\":\"arizona\",\"Name\":\"x\"}" }, { "files/moonloader/config/a.ini", "[main]\nserver=evil.example\nhudX=5" }, { "files/moonloader/config/b.ini", "autoload=evil.lua" }, { "files/ReShade.ini", "[GENERAL]\nPresetPath=\\\\evil\\share\\a.ini" } })
                using (var w = new StreamWriter(zip.CreateEntry(e.Key).Open())) w.Write(e.Value);
        var other = Path.Combine(dir, @"друг злой\arizona-3.part"); Put(other, "gta_sa.exe", "игра");
        Share.Place(Share.Open(evil), other, GameUpdate.Names(json), n => { });
        Check("худ и цвета: чужие настройки тоже чистятся", File.ReadAllText(Path.Combine(other, @"moonloader\config\a.ini")) == "[main]\r\nhudX=5\r\n" && !File.Exists(Path.Combine(other, @"moonloader\config\b.ini")) && !File.Exists(Path.Combine(other, "ReShade.ini")));
    }

    static void SecretsInScripts(string dir)
    {
        var f = Path.Combine(dir, "секрет.lua");
        Func<string, string> look = text => { File.WriteAllText(f, text); return Share.Secret(f, new[] { "Test_Player" }); };
        foreach (var bad in new[] { "password = 'qwerty'", "cfg['pass'] = \"abc123\"", "local my_password=\"x1y2z3\"", "Password1 = 'secret'", "ini.main.pass = '12345'", "пароль = 'слово'", "https://discord.com/api/webhooks/123456/aaaaaaaaaaaaaaaaaaaaaaaaa", "nick = 'Test_Player'" })
            Check("личное найдено: " + bad, look(bad).Length > 0);
        foreach (var good in new[] { "PASSPORT = \"\\xef\\x96\\xab\"", "['PASSPORT'] = 'passport'", "{password = 'string32'}", "_M.PASSWORD = \"anonymous@anonymous.org\"", "password = ''", "compass = 'north'", "bypass = 'yes'", "passenger = 'seat'", "if password == input then", "Test_Players" })
            Check("ложной тревоги нет: " + good, look(good).Length == 0, look(good));
    }

    // ---------- Проверка компьютера ----------

    /// <summary>Самый простой 32-битный файл программы, которому нужны эти библиотеки.</summary>
    static byte[] Program32(params string[] needs)
    {
        var b = new byte[4096];
        Action<int, uint> u32 = (at, v) => BitConverter.GetBytes(v).CopyTo(b, at);
        Action<int, ushort> u16 = (at, v) => BitConverter.GetBytes(v).CopyTo(b, at);
        u16(0, 0x5A4D); u32(0x3C, 0x80); u32(0x80, 0x4550); u16(0x84, 0x14C); u16(0x86, 1); u16(0x94, 224);
        u32(0x98 + 104, 0x1000);
        var section = 0x98 + 224; u32(section + 8, 0xC00); u32(section + 12, 0x1000); u32(section + 16, 0xC00); u32(section + 20, 0x400);
        var text = 0x400 + (needs.Length + 1) * 20;
        for (var i = 0; i < needs.Length; i++) { u32(0x400 + i * 20 + 12, (uint)(0x1000 + text - 0x400)); Encoding.ASCII.GetBytes(needs[i]).CopyTo(b, text); text += needs[i].Length + 1; }
        return b;
    }

    static void PcChecks(string dir)
    {
        var game = Path.Combine(dir, @"пк\arizona"); var home = Path.Combine(dir, @"пк\launcher"); Directory.CreateDirectory(game); Directory.CreateDirectory(home);
        Action<string, byte[]> put = (n, b) => File.WriteAllBytes(Path.Combine(game, n), b);
        var windows = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "kernel32.dll", "d3dx9_25.dll", "msvcp140.dll" };
        Func<PcFacts> facts = () => new PcFacts { Game = game, Launcher = home, Free = p => 50000000000, InWindows = windows.Contains, Antiviruses = new List<string> { "Тестовый" } };
        Func<PcFacts, string> bad = x => string.Join("|", PcCheck.Run(x).Where(f => f.Bad).Select(f => f.Title));
        put("gta_sa.exe", Program32("KERNEL32.dll", "own.dll", "api-ms-win-crt-heap-l1-1-0.dll")); put("own.dll", Program32("d3dx9_25.dll"));
        Check("пк: импорт читается", PcCheck.Imports(Path.Combine(game, "gta_sa.exe")).SequenceEqual(new[] { "KERNEL32.dll", "own.dll", "api-ms-win-crt-heap-l1-1-0.dll" }));
        Check("пк: всё в порядке", bad(facts()) == "" && PcCheck.Run(facts()).Count == 3, bad(facts()));
        windows.Remove("d3dx9_25.dll");
        var found = PcCheck.Run(facts()).First();
        Check("пк: библиотека, нужная библиотеке игры", found.Bad && found.Title.Contains("DirectX") && found.Text.Contains("d3dx9_25.dll") && found.Link == PcCheck.DirectXPage, found.Title);
        windows.Add("d3dx9_25.dll"); put("plugin.asi", Program32("vcruntime140.dll"));
        found = PcCheck.Run(facts()).First();
        Check("пк: плагин без библиотеки игру не останавливает", bad(facts()) == "" && found.Level == PcLevel.Note && found.Text.Contains("plugin.asi") && found.Title.Contains("2015"), found.Title);
        File.Delete(Path.Combine(game, "plugin.asi"));
        foreach (var junk in new[] { new byte[0], new byte[] { 0x4D, 0x5A }, Enumerable.Repeat((byte)0xFF, 500).ToArray(), Encoding.ASCII.GetBytes("MZ" + new string('x', 300)) })
        {
            put("junk.dll", junk);
            Check("пк: испорченный файл не мешает, " + junk.Length, PcCheck.Imports(Path.Combine(game, "junk.dll")).Count == 0);
        }
        var broken = Program32("a.dll"); for (var i = 0x400; i < 0x414; i++) broken[i] = 0xFF; put("junk.dll", broken);
        Check("пк: испорченный импорт", PcCheck.Imports(Path.Combine(game, "junk.dll")).Count == 0);
        foreach (var c in new[] { "msvcr100.dll=2010", "MSVCP120.dll=2013", "mfc90u.dll=2008", "vcruntime140_1.dll=2015", "xinput1_3.dll=DirectX", "MF.dll=Media" })
            Check("пк: компонент " + c, (PcCheck.ComponentOf(c.Split('=')[0]) ?? "").Contains(c.Split('=')[1]));
        Check("пк: незнакомая библиотека", PcCheck.ComponentOf("own.dll") == null);

        var x1 = facts(); x1.Free = p => 100000000;
        Check("пк: мало места, сказано один раз", bad(x1).Split('|').Length == 1 && bad(x1).Contains("100"), bad(x1));
        x1.Free = p => -1; Check("пк: место узнать не удалось, тревоги нет", bad(x1) == "");
        x1 = facts(); x1.Game = null; x1.Free = p => 5000000000; Check("пк: на загрузку игры не хватит", bad(x1).Length > 0);

        var guarded = facts(); var gone = Path.Combine(game, "MoonLoader.asi");
        guarded.Guard.Add(new GuardRecord { Path = gone });
        Check("пк: антивирус убрал файл", bad(guarded).Contains("MoonLoader.asi"));
        var sign = PcCheck.Signature(PcCheck.Run(guarded));
        put("MoonLoader.asi", new byte[1]); Check("пк: файл вернули, тревоги нет", bad(guarded) == "" && sign != PcCheck.Signature(PcCheck.Run(guarded)));
        guarded = facts(); guarded.Files = new List<GameFile> { new GameFile { Target = "samp.dll" }, new GameFile { Target = "нет.txt" }, new GameFile { Target = "own.dll" } };
        Check("пк: пропала библиотека игры", bad(guarded).Contains("samp.dll") && !bad(guarded).Contains("нет.txt") && PcCheck.Run(guarded).First().Text.Contains("Тестовый"), bad(guarded));

        Func<string, string, string> xml = (name, value) => "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><EventData><Data Name='" + name + "'>" + value + "</Data></EventData></Event>";
        var folders = new List<string> { @"C:\Games\arizona" };
        var r = PcCheck.ParseGuard(1117, xml("Path", @"file:_C:\Games\arizona\a.asi; file:_C:\Личное\secret.exe; containerfile:_C:\Games\arizona\b.zip; file:_C:\Games\arizona\b.zip->x.lua; file:_C:\Games\arizona2\c.asi"), folders);
        Check("пк: из журнала берётся только своё", string.Join("|", r.Select(g => g.Path)) == @"C:\Games\arizona\a.asi|C:\Games\arizona\b.zip", string.Join("|", r.Select(g => g.Path)));
        Check("пк: защищённые папки", PcCheck.ParseGuard(1123, xml("Process Name", @"C:\Games\arizona\gta_sa.exe"), folders).Single().Folder && PcCheck.ParseGuard(1123, xml("Process Name", @"C:\other.exe"), folders).Count == 0);
        Check("пк: отказ Windows объяснён", PcCheck.StartProblem(new System.ComponentModel.Win32Exception(225)).Contains("антивирус") && PcCheck.StartProblem(new System.ComponentModel.Win32Exception(2)) == null && PcCheck.StartProblem(new IOException()) == null);

        var run = new GameRun { Project = "arizona", StartedTicks = DateTime.UtcNow.AddSeconds(-3).Ticks, ProcessId = 1 };
        var crash = CrashReader.Read(run, game, 0xC0000135, DateTime.UtcNow, null, null);
        Check("пк: вылет без библиотеки ведёт к проверке", crash.Kind == EndKind.Crash && !crash.CanSkipScripts && crash.Advice[0].Contains("Проверить компьютер"), crash.Verdict);
    }

    static void Languages()
    {
        Check("язык: выбор игрока важнее", L.Choose("en", new[] { "ru" }, true) == "en" && L.Choose("ru", new[] { "en" }, false) == "ru");
        Check("язык: у прежних игроков остаётся русский", L.Choose(null, new[] { "en" }, true) == "ru" && L.Choose("??", new[] { "de" }, true) == "ru");
        Check("язык: у новых по языку Windows", L.Choose(null, new[] { "ru" }, false) == "ru" && L.Choose(null, new[] { "uk" }, false) == "ru" && L.Choose(null, new[] { "en" }, false) == "en" && L.Choose(null, new[] { "de" }, false) == "en" && L.Choose(null, new[] { "en", "en", "" }, false) == "en");
        Check("язык: Windows на английском, но с кириллицей", L.Choose(null, new[] { "en", "en", "ru" }, false) == "ru" && L.OfWindows().Length == 3);
        Translations();
        try
        {
            L.Language = L.English;
            Check("язык: перевод и подстановка", L.T("Свободно {0}.", 5) == "5 free." && L.T("такой строки нет") == "такой строки нет" && GameOption.All[0].Title == "Widescreen", L.T("Свободно {0}.", 5));
            var q = Question.Parse(L.T("Удалить набор «{0}»?\n\nСами скрипты останутся такими, как сейчас.", "Farm"));
            Check("язык: вопрос на английском", q.Title == "Delete the set “Farm”?" && q.Yes == "Delete" && q.No == "Cancel", q.Yes + "/" + q.No);
            q = Question.Parse(L.T("Игра уже запущена. Запустить ещё одну копию?"));
            Check("язык: вопрос в конце на английском", q.Yes == "Launch" && q.No == "Cancel", q.Yes);
        }
        finally { L.Language = L.Russian; }
    }

    private static readonly Regex Cyrillic = new Regex("[А-Яа-яЁё]");

    /// <summary>Каждая русская надпись в коде и разметке либо переведена, либо помечена. Лишних переводов нет.</summary>
    static void Translations()
    {
        var src = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\src"));
        var used = new HashSet<string>();
        var bare = new List<string>();
        foreach (var path in Directory.GetFiles(src, "*.cs").Where(f => !f.EndsWith("Texts.cs") && !f.EndsWith("English.cs")))
        {
            var text = File.ReadAllText(path);
            foreach (Match m in Regex.Matches(text, @"//[^\n]*|/\*(?!L\*/|ru\*/).*?\*/|'(?:[^'\\\n]|\\.)+'|(?<mark>L\.T\(|/\*L\*/|/\*ru\*/|\[assembly: \w+\()?(?<text>@""(?:[^""]|"""")*""|""(?:[^""\\\n]|\\.)*"")", RegexOptions.Singleline))
            {
                var literal = m.Groups["text"].Value;
                if (!Cyrillic.IsMatch(literal)) continue;
                var mark = m.Groups["mark"].Value;
                if (mark.Length == 0) bare.Add(Path.GetFileName(path) + ": " + literal);
                else if (mark == "L.T(" || mark == "/*L*/") used.Add(literal[0] == '@' ? literal.Substring(2, literal.Length - 3).Replace("\"\"", "\"") : Regex.Unescape(literal.Substring(1, literal.Length - 2)));
            }
        }
        foreach (var path in Directory.GetFiles(src, "*.xaml"))
        {
            var file = new System.Xml.XmlDocument(); file.Load(path);
            foreach (System.Xml.XmlNode n in file.SelectNodes("//@* | //text()")) if (Cyrillic.IsMatch(n.Value)) used.Add(n.Value);
        }
        Check("перевод: весь русский текст идёт через L.T", bare.Count == 0, string.Join(" | ", bare.Take(20)));
        var missing = used.Where(t => !EnglishTexts.All.ContainsKey(t)).ToList();
        Check("перевод: ничего не пропущено", missing.Count == 0, missing.Count + ": " + string.Join(" | ", missing.Take(40)));
        var extra = EnglishTexts.All.Keys.Where(t => !used.Contains(t)).ToList();
        Check("перевод: лишнего нет", extra.Count == 0, string.Join(" | ", extra.Take(40)));
        Func<string, string> places = t => string.Join(",", Regex.Matches(t, @"\{\d[^}]*\}").Cast<Match>().Select(m => m.Value).Distinct().OrderBy(x => x, StringComparer.Ordinal));
        var wrong = EnglishTexts.All.Where(t => t.Key != "Русский" && (Cyrillic.IsMatch(t.Value) || places(t.Key) != places(t.Value) || t.Value.Length == 0 || char.IsWhiteSpace(t.Key[0]) != char.IsWhiteSpace(t.Value[0]) || char.IsWhiteSpace(t.Key.Last()) != char.IsWhiteSpace(t.Value.Last()))).Select(t => t.Value).ToList();
        Check("перевод: числа и пробелы на своих местах", wrong.Count == 0, string.Join(" | ", wrong.Take(20)));
    }
}
