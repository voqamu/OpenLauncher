// «Поделиться сборкой»: один файл .olbuild с модами, без самой игры. Это обычный архив zip.
//
// Что попадает в файл, решает список разрешённого, а не запрещённого: незнакомое остаётся дома.
//   - Настройки скриптов целиком не попадают никогда. Из файлов .ini берутся только строки с цветами, худом и графикой, см. ShareLook.cs.
//   - Пароль или токен могут быть вписаны и в сам скрипт. Такие файлы лаунчер отмечает и сам не добавляет.
//   - Журналы, чат-логи, скриншоты и программы .exe тоже не попадают.
// Чужой файл проверяется по тем же правилам: путь не выведет за пределы папки игры, а файлы самой игры с кодом не заменятся.
// Ставится он только в новую сборку, поэтому нынешняя игра не меняется.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    public enum ShareKind { Scripts, Libraries, Plugins, Mods, GameFiles, Look }

    /// <summary>Одна строка в окне: скрипт, плагин, мод или все библиотеки вместе.</summary>
    public sealed class ShareItem
    {
        public ShareKind Kind;
        public string Title { get; set; }
        public List<string> Files = new List<string>();
        public long Size;
        public bool Chosen { get; set; }
        /// <summary>Почему лаунчер не добавил это сам, или пусто.</summary>
        public string Warning { get; set; }
        /// <summary>Сколько строк взято из файла настроек.</summary>
        public int Lines;
        public string Details { get { return Kind == ShareKind.Look ? L.T("настроек цвета и худа: {0}", Lines) : (Files.Count > 1 ? L.T("файлов: {0}, ", Files.Count) : "") + Share.SizeText(Size); } }
    }

    public sealed class SharePlan
    {
        public string Game;
        public List<ShareItem> Items = new List<ShareItem>();
        public List<string> Nicks = new List<string>();
        /// <summary>Сколько настроек и других личных файлов осталось дома.</summary>
        public int Skipped;
    }

    /// <summary>Описание внутри файла.</summary>
    public sealed class ShareInfo
    {
        public int Format { get; set; }
        public string Project { get; set; }
        public string Name { get; set; }
    }

    /// <summary>Проверенный файл друга.</summary>
    public sealed class SharedBuild
    {
        public string Path;
        public ShareInfo Info;
        public List<string> Files = new List<string>();
        public long Size;
        /// <summary>Скрипты и программы: они получат права игры.</summary>
        public int CodeCount { get { return Files.Count(Share.IsCode); } }
        /// <summary>Программы, которые загрузит сама игра, например d3d9.dll. Библиотеки скриптов сюда не входят.</summary>
        public List<string> Programs { get { return Files.Where(f => Share.IsCode(f) && !f.StartsWith(Mods.FolderName + "\\", StringComparison.OrdinalIgnoreCase)).Select(System.IO.Path.GetFileName).ToList(); } }
    }

    public static class Share
    {
        public const string Extension = ".olbuild";
        private const string InfoName = "build.json", Prefix = "files/";
        private const int Format = 1, MostFiles = 20000;
        private const long MostBytes = 20000000000;

        private static HashSet<string> Set(string names) { return new HashSet<string>(names.Split(' ').Select(n => "." + n), StringComparer.OrdinalIgnoreCase); }

        private static readonly HashSet<string> Code = Set("lua luac asi dll sf cs cleo");
        private static readonly HashSet<string> Media = Set("png jpg jpeg bmp gif webp svg tga dds ttf otf wav mp3 ogg txd dff img col ifp");
        // В модах для modloader это содержимое мода, а не настройки игрока.
        private static readonly HashSet<string> Data = Set("dat cfg ide ipl fxp gxt fxt scm txt");
        private static readonly HashSet<string> Shaders = Set("fx fxh png jpg jpeg dds bmp tga cube");
        private static readonly string[] AssetFolders = { "models", "data", "anim", "audio", "text", "realskybox", "neo" }, MediaFolders = { "samp", "arizona", "fontcustom" }, ModFolders = { "modloader", "mods" };
        internal const string ShaderFolder = "reshade-shaders", Direct3D = "d3d9.dll";
        // Из корня игры берутся только эти картинки и шрифты: рядом с ними лежат снимки экрана.
        private static readonly string[] RootFiles = { "lua51.dll", Direct3D, "colorcycle.dat", "mouse.png", "sampgui.png", "gtaweap3.ttf", "sampaux3.ttf" };
        // Файлы .dat самой игры, от которых зависят цвета и худ. Остальные лаунчер считает настройками и не берёт.
        private static readonly Regex LookData = new Regex(@"\A(data\\(timecyc\w*|fonts|gtasa_radarBlip\w*)\.dat|colorcycle\.dat|(realskybox|neo)\\.+\.dat)\z", RegexOptions.IgnoreCase);
        private static readonly string[] Devices = { "con", "prn", "aux", "nul" };

        public static bool IsCode(string target) { return Code.Contains(System.IO.Path.GetExtension(target)); }

        // ---------- Что можно ----------

        /// <summary>Можно ли такому файлу быть в сборке. Одно правило и для отправки, и для чужого файла.</summary>
        /// <param name="target">Путь от папки игры, например moonloader\my.lua.</param>
        public static bool IsAllowed(string target)
        {
            var parts = target.Split('\\');
            if (target.Length > 200 || parts.Any(p => !IsSafe(p))) return false;
            var type = System.IO.Path.GetExtension(target);
            var first = parts[0].ToLowerInvariant();
            if (parts.Length == 1) return type.Equals(".asi", StringComparison.OrdinalIgnoreCase) || ShareLook.IsSettings(target) || RootFiles.Contains(first);
            // Из настроек потом берутся только подходящие строки, см. ShareLook.cs.
            if (ShareLook.IsSettings(target)) return (first == Mods.FolderName || first == "cleo" || first == "realskybox" || ModFolders.Contains(first)) && !parts[1].StartsWith(".");
            if (first == ShaderFolder) return Shaders.Contains(type);
            if (first == Mods.FolderName) return !parts[1].Equals("config", StringComparison.OrdinalIgnoreCase) && (Code.Contains(type) || Media.Contains(type));
            if (ModFolders.Contains(first)) return !parts[1].StartsWith(".") && (Code.Contains(type) || Media.Contains(type) || Data.Contains(type));
            if (first == "cleo") return Code.Contains(type) || Media.Contains(type) || type.Equals(".fxt", StringComparison.OrdinalIgnoreCase);
            if (first == "sampfuncs") return type.Equals(".sf", StringComparison.OrdinalIgnoreCase);
            if (MediaFolders.Contains(first)) return Media.Contains(type);
            return AssetFolders.Contains(first) && (Media.Contains(type) || Data.Contains(type));
        }

        private static bool IsSafe(string name)
        {
            if (!FileCheck.IsSafeName(name) || name != name.Trim() || name.EndsWith(".")) return false;
            var bare = name.Split('.')[0].ToLowerInvariant();
            return !Devices.Contains(bare) && !Regex.IsMatch(bare, @"\A(com|lpt)\d\z");
        }

        // ---------- Личное внутри скриптов ----------

        private static readonly Regex Password = new Regex(/*ru*/@"(?<![a-zа-я])(?:password|passwd|pass|parol|пароль|pincode)(?![a-zа-я])\w*[""'\]]*\s*=\s*([""'])(?!\s*\1)([^""'\r\n\\]{3,64})\1", RegexOptions.IgnoreCase);
        // Так в библиотеках описывают поле с паролем и вход без пароля, самого пароля там нет.
        private static readonly Regex NotPassword = new Regex(@"\A(string\d*|u?int\d*|bool\d*|float|number|password|anonymous.*)\z", RegexOptions.IgnoreCase);
        private static readonly Regex Token = new Regex(@"\b\d{8,10}:[A-Za-z0-9_-]{35}\b|discord(?:app)?\.com/api/webhooks/\d+/[\w-]{20,}|vk1\.a\.[\w-]{20,}");

        /// <summary>Что личное нашлось в файле. Пусто, если ничего.</summary>
        /// <param name="nicks">Ники игрока.</param>
        public static string Secret(string path, IEnumerable<string> nicks)
        {
            // В текстах внутри модов тоже можно встретить ник или ключ. Большие файлы это данные, а не тексты.
            if (!IsCode(path) && !(Data.Contains(System.IO.Path.GetExtension(path)) && new FileInfo(path).Length < 2000000)) return "";
            var bytes = File.ReadAllBytes(path);
            var plain = System.IO.Path.GetExtension(path).Equals(".lua", StringComparison.OrdinalIgnoreCase);
            var text = plain ? Mods.Decode(bytes) : Encoding.GetEncoding(28591).GetString(bytes);
            if (Token.IsMatch(text)) return L.T("внутри ключ от бота или вебхука");
            if (plain && Password.Matches(text).Cast<Match>().Any(m => !NotPassword.IsMatch(m.Groups[2].Value))) return L.T("внутри есть что-то похожее на пароль");
            if (nicks.Any(n => n.Length >= 3 && Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(n) + @"(?!\w)"))) return L.T("внутри ваш ник");
            return "";
        }

        // ---------- Отправка ----------

        /// <summary>Находит моды в папке игры. Ничего не меняет.</summary>
        /// <param name="json">Официальный список файлов.</param>
        /// <param name="installed">Какие официальные файлы ставил лаунчер, или пустой список.</param>
        public static SharePlan Plan(string game, string json, string graphics, Dictionary<string, string> installed, IEnumerable<string> nicks)
        {
            var plan = new SharePlan { Game = System.IO.Path.GetFullPath(game).TrimEnd('\\') };
            var official = GameUpdate.Names(json);
            var names = plan.Nicks = nicks.Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
            var libraries = new ShareItem { Kind = ShareKind.Libraries, Title = L.T("MoonLoader, библиотеки и файлы скриптов"), Chosen = true, Warning = "" };
            foreach (var target in Files(plan.Game, "", official))
            {
                if (!IsAllowed(target))
                {
                    // Выключенный скрипт другу не нужен, это не настройка.
                    if (!target.EndsWith(Mods.Disabled, StringComparison.OrdinalIgnoreCase)) plan.Skipped++;
                    continue;
                }
                if (ShareLook.IsSettings(target)) { AddLook(plan, target); continue; }
                var path = System.IO.Path.Combine(plan.Game, target);
                var parts = target.Split('\\');
                var warning = Secret(path, names);
                if (Is(target, Direct3D) && warning.Length == 0 && !IsReShade(path)) warning = L.T("это не ReShade. Проверьте, откуда этот файл");
                var script = parts.Length == 2 && Is(parts[0], Mods.FolderName) && IsCode(target);
                var shared = !script && (Is(parts[0], Mods.FolderName) || Is(target, MoonLoader.AsiName) || Is(target, "lua51.dll"));
                if (shared && warning.Length == 0) { Add(libraries, target, path); continue; }

                var kind = script ? ShareKind.Scripts : shared ? ShareKind.Libraries : ModFolders.Contains(parts[0].ToLowerInvariant()) || Is(parts[0], ShaderFolder) ? ShareKind.Mods : IsCode(target) ? ShareKind.Plugins : ShareKind.GameFiles;
                var title = script ? parts[1] : kind == ShareKind.Mods && warning.Length == 0 && Is(parts[0], ShaderFolder) ? ShaderFolder : kind == ShareKind.Mods && parts.Length > 2 && warning.Length == 0 ? parts[1] : target;
                var item = plan.Items.FirstOrDefault(i => i.Kind == kind && Is(i.Title, title) && i.Warning == warning);
                if (item == null) plan.Items.Add(item = new ShareItem { Kind = kind, Title = title, Chosen = warning.Length == 0, Warning = warning });
                Add(item, target, path);
            }
            if (libraries.Files.Count > 0) plan.Items.Add(libraries);

            // Файлы самой игры, которые заменил мод, например текстуры.
            var files = GameUpdate.Parse(json, graphics ?? Graphics.Old);
            var check = GameUpdate.Check(files, game, installed);
            // Файлы res предназначены для правки, поэтому сверка их пропускает. Среди них шрифты худа и настройки неба.
            var edited = files.Where(f => f.Type == "res" && IsAllowed(f.Target) && File.Exists(System.IO.Path.Combine(game, f.Target)) && !FileCheck.Md5(System.IO.Path.Combine(game, f.Target)).Equals(f.Hash, StringComparison.OrdinalIgnoreCase));
            foreach (var f in check.Own.Concat(check.KeptFiles.Where(f => LookData.IsMatch(f.Target) || ShareLook.IsGraphic(f.Target))).Concat(edited))
            {
                if (IsCode(f.Target) || !IsAllowed(f.Target)) continue;
                if (ShareLook.IsSettings(f.Target)) { AddLook(plan, f.Target); continue; }
                var item = new ShareItem { Kind = ShareKind.GameFiles, Title = f.Target, Chosen = true, Warning = "" };
                Add(item, f.Target, System.IO.Path.Combine(plan.Game, f.Target));
                plan.Items.Add(item);
            }
            plan.Items = plan.Items.OrderBy(i => i.Kind).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            return plan;
        }

        private static void AddLook(SharePlan plan, string target)
        {
            var clean = ReadLook(plan, target);
            if (clean.Length == 0) { plan.Skipped++; return; }
            plan.Items.Add(new ShareItem { Kind = ShareKind.Look, Title = target, Files = new List<string> { target }, Size = clean.Length, Lines = ShareLook.Count(clean), Chosen = true, Warning = "" });
        }

        private static byte[] ReadLook(SharePlan plan, string target)
        {
            var path = System.IO.Path.Combine(plan.Game, target);
            return new FileInfo(path).Length > ShareLook.MostBytes ? new byte[0] : ShareLook.Clean(target, File.ReadAllBytes(path), plan.Nicks, plan.Game);
        }

        private static bool IsReShade(string path) { return (System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductName ?? "").IndexOf("ReShade", StringComparison.OrdinalIgnoreCase) >= 0; }

        private static bool Is(string a, string b) { return a.Equals(b, StringComparison.OrdinalIgnoreCase); }

        private static void Add(ShareItem item, string target, string path)
        {
            item.Files.Add(target);
            item.Size += new FileInfo(path).Length;
        }

        private static IEnumerable<string> Files(string game, string relative, HashSet<string> official)
        {
            var folder = new DirectoryInfo(System.IO.Path.Combine(game, relative));
            foreach (var f in folder.GetFiles())
            {
                var target = System.IO.Path.Combine(relative, f.Name);
                if (!official.Contains(target) && (f.Attributes & FileAttributes.ReparsePoint) == 0) yield return target;
            }
            foreach (var d in folder.GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0))
                foreach (var target in Files(game, System.IO.Path.Combine(relative, d.Name), official)) yield return target;
        }

        /// <summary>Пишет выбранное в файл. Прежний файл с таким именем заменяется, только когда новый готов.</summary>
        /// <param name="progress">Сколько байт готово. Может остановить запись, бросив OperationCanceledException.</param>
        public static void Write(SharePlan plan, Project project, string name, string path, Action<long> progress)
        {
            var part = path + ".part";
            try
            {
                using (var to = new FileStream(part, FileMode.Create, FileAccess.Write))
                using (var zip = new ZipArchive(to, ZipArchiveMode.Create))
                {
                    using (var w = new StreamWriter(zip.CreateEntry(InfoName).Open(), new UTF8Encoding(false)))
                        w.Write(new JavaScriptSerializer().Serialize(new ShareInfo { Format = Format, Project = project.Id, Name = name }));
                    long done = 0;
                    foreach (var target in plan.Items.Where(i => i.Chosen).SelectMany(i => i.Files).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (!IsAllowed(target)) throw new InvalidOperationException(target);
                        var entry = zip.CreateEntry(Prefix + target.Replace('\\', '/'), CompressionLevel.Fastest);
                        entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero); // время на компьютере игрока другу знать незачем
                        using (var from = ShareLook.IsSettings(target) ? (Stream)new MemoryStream(ReadLook(plan, target)) : new FileStream(System.IO.Path.Combine(plan.Game, target), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var into = entry.Open()) done = Pump(from, into, long.MaxValue, done, progress);
                    }
                }
                if (File.Exists(path)) File.Replace(part, path, null); else File.Move(part, path);
            }
            finally { File.Delete(part); }
        }

        private static long Pump(Stream from, Stream to, long limit, long done, Action<long> progress)
        {
            var buffer = new byte[1 << 17];
            long own = 0;
            for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0; )
            {
                own += n;
                if (own > limit) throw new InvalidDataException();
                to.Write(buffer, 0, n);
                progress(done + own);
            }
            return done + own;
        }

        // ---------- Файл друга ----------

        /// <summary>Читает и проверяет файл, ничего не распаковывая.</summary>
        public static SharedBuild Open(string path)
        {
            var build = new SharedBuild { Path = path };
            try
            {
                using (var zip = ZipFile.OpenRead(path))
                {
                    var info = zip.GetEntry(InfoName);
                    if (info == null || info.Length > 100000) throw new IOException(L.T("это не сборка Open Launcher"));
                    using (var r = new StreamReader(info.Open(), Encoding.UTF8))
                    {
                        var text = new char[100001];
                        build.Info = new JavaScriptSerializer().Deserialize<ShareInfo>(new string(text, 0, r.ReadBlock(text, 0, text.Length)));
                    }
                    if (build.Info == null || build.Info.Format < 1 || !Project.All.Any(p => p.Id == build.Info.Project)) throw new IOException(L.T("это не сборка Open Launcher"));
                    if (build.Info.Format > Format) throw new IOException(L.T("сборка сделана в более новой версии лаунчера, обновите его"));
                    build.Info.Name = Regex.Replace(build.Info.Name ?? "", @"[\p{C}]", "").Trim();

                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var e in zip.Entries.Where(e => e != info && e.FullName != InfoName))
                    {
                        var target = Target(e);
                        if (target == null || !IsAllowed(target) || !seen.Add(target)) throw new IOException(L.T("внутри лишний файл {0}, такую сборку ставить нельзя", Short(e.FullName)));
                        build.Files.Add(target);
                        build.Size += e.Length;
                        if (build.Files.Count > MostFiles || build.Size > MostBytes) throw new IOException(L.T("сборка слишком большая"));
                    }
                }
            }
            catch (InvalidDataException) { throw new IOException(L.T("файл повреждён, попросите прислать его ещё раз")); }
            catch (ArgumentException) { throw new IOException(L.T("это не сборка Open Launcher")); }
            catch (InvalidOperationException) { throw new IOException(L.T("это не сборка Open Launcher")); }
            if (build.Files.Count == 0) throw new IOException(L.T("в сборке нет файлов"));
            return build;
        }

        private static string Target(ZipArchiveEntry e)
        {
            return e.FullName.StartsWith(Prefix, StringComparison.Ordinal) && e.FullName.IndexOf('\\') < 0 ? e.FullName.Substring(Prefix.Length).Replace('/', '\\') : null;
        }

        private static string Short(string name) { return name.Length > 60 ? name.Substring(0, 60) + "…" : name; }

        /// <summary>Кладёт моды в новую, ещё не готовую сборку.</summary>
        /// <param name="official">Имена из официального списка: программы и библиотеки самой игры не заменяются.</param>
        public static void Place(SharedBuild build, string game, HashSet<string> official, Action<long> progress)
        {
            if (!game.EndsWith(Builds.Unfinished, StringComparison.Ordinal)) throw new ArgumentException(game);
            var bad = build.Files.FirstOrDefault(f => IsCode(f) && official.Contains(f));
            if (bad != null) throw new IOException(L.T("сборка пытается заменить файл самой игры {0}, такую ставить нельзя", bad));
            if (build.Files.Any(f => System.IO.Path.Combine(game, f).Length >= 260)) throw new IOException(L.T("путь к лаунчеру слишком длинный для копии, перенесите его ближе к корню диска"));
            try
            {
                using (var zip = ZipFile.OpenRead(build.Path))
                {
                    long done = 0;
                    var wanted = new HashSet<string>(build.Files, StringComparer.OrdinalIgnoreCase);
                    var placed = 0;
                    foreach (var e in zip.Entries)
                    {
                        var target = Target(e);
                        if (target == null || !wanted.Contains(target)) continue; // за это время файл могли подменить
                        var path = System.IO.Path.Combine(game, target);
                        placed++;
                        if (ShareLook.IsSettings(target))
                        {
                            // Чужим настройкам верим не больше, чем своим: остаются только цвета, худ и графика.
                            byte[] clean;
                            using (var from = e.Open())
                            using (var all = new MemoryStream())
                            {
                                done = Pump(from, all, Math.Min(e.Length, ShareLook.MostBytes), done, progress);
                                clean = ShareLook.Clean(target, all.ToArray(), new string[0], null);
                            }
                            if (clean.Length == 0) continue;
                            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                            File.WriteAllBytes(path, clean);
                            continue;
                        }
                        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                        using (var from = e.Open())
                        using (var to = new FileStream(path, FileMode.Create, FileAccess.Write)) done = Pump(from, to, e.Length, done, progress);
                    }
                    if (placed != build.Files.Count || done > build.Size) throw new InvalidDataException();
                }
            }
            catch (InvalidDataException) { throw new IOException(L.T("файл повреждён, попросите прислать его ещё раз")); }
        }

        public static string SizeText(long bytes)
        {
            return bytes < 1000000 ? L.T("{0} КБ", (bytes + 999) / 1000) : bytes < 1000000000 ? L.T("{0} МБ", (bytes + 999999) / 1000000) : L.T("{0:0.0} ГБ", bytes / 1e9);
        }
    }
}
