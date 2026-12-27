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
        foreach (var good in new[] { "my.asi", "MoonLoader.asi", "lua51.dll", @"moonloader\a.lua", @"moonloader\lib\mimgui\init.lua", @"moonloader\lib\x.dll", @"moonloader\resource\a.png", @"modloader\car\infernus.dff", @"modloader\car\handling.cfg", @"cleo\a.cs", @"models\gta3.img", @"data\handling.cfg", @"SAMPFUNCS\a.sf" })
            Check("в сборку можно: " + good, Share.IsAllowed(good));
        foreach (var bad in new[] { "x.exe", "gta_sa.exe", "samp.dll", "my.ini", "a.lua", @"moonloader\config\a.lua", @"moonloader\Config\sub\a.lua", @"moonloader\a.ini", @"moonloader\data\a.json", @"moonloader\a.db", @"moonloader\a.txt", @"moonloader\note", @"moonloader\a.exe", @"moonloader\a.bat", @"modloader\.data\a.dat", @"modloader\a\b.ini", @"cef\a.dll", @"..\a.asi", @"moonloader\..\..\a.lua", @"C:\a.asi", @"moonloader\a.lua:x.lua", @"moonloader\con.lua", @"moonloader\a.lua.", @"moonloader\ a.lua", @"moonloader\\a.lua", @"preloading_plugins\a.dll", @"profile\a.png", @"builds\a.png", "" })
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
        foreach (var bad in new[] { "files/../../evil.asi", "files/moonloader/../../evil.lua", "files/evil.exe", "evil.asi", @"files\evil.asi", "files//evil.asi", "files/C:/evil.asi", "files/moonloader/config/a.lua", "files/moonloader/a.ini", "files/moonloader/", "files/gta_sa.exe" })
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

    static void Languages()
    {
        Check("язык: выбор игрока важнее", L.Choose("en", "ru", true) == "en" && L.Choose("ru", "en", false) == "ru");
        Check("язык: у прежних игроков остаётся русский", L.Choose(null, "en", true) == "ru" && L.Choose("??", "de", true) == "ru");
        Check("язык: у новых по языку Windows", L.Choose(null, "ru", false) == "ru" && L.Choose(null, "uk", false) == "ru" && L.Choose(null, "en", false) == "en" && L.Choose(null, "de", false) == "en");
    }
}
