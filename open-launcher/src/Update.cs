// Обновление портативной игры. Игру в C:\Games обновляет официальный лаунчер, а копию рядом с нашим больше некому.
//   1. Файлы игры сверяются с официальным списком. Скриптов в нём нет, поэтому moonloader не затрагивается.
//   2. Изменившиеся скачиваются в папку update и проверяются по официальной сумме. Игра при этом не меняется.
//   3. Когда скачано всё, файлы ставятся разом. При ошибке возвращаются прежние.
//
// Чтобы отличить настройки игрока от просто устаревшего файла, лаунчер помнит в installed-*.json,
// какие официальные файлы стояли раньше. Файл, который не совпал ни с прежним, ни с новым, изменил сам игрок.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    /// <summary>Файл из официального списка.</summary>
    public sealed class GameFile
    {
        public string Target;   // models\trees.img
        public string UrlPath;  // models/trees.img_default
        public string Type, Hash;
        public long Size, Date; // Date: время изменения, которое ставит официальный лаунчер, секунды с 1970 года

        public string Mark { get { return Size + "|" + Date + "|" + Hash; } }
    }

    public sealed class UpdatePlan
    {
        public readonly List<GameFile> Download = new List<GameFile>();
        /// <summary>Из них те, что изменил игрок: перед заменой сохраняется копия.</summary>
        public readonly List<GameFile> Own = new List<GameFile>();
        /// <summary>Настройки, изменённые игроком: они не обновляются.</summary>
        public List<string> Kept { get { return KeptFiles.Select(f => f.Target).ToList(); } }
        public readonly List<GameFile> KeptFiles = new List<GameFile>();
        /// <summary>Изменённые файлы, которые предназначены для правки. Ищутся только при полной сверке.</summary>
        public readonly List<GameFile> Editable = new List<GameFile>();
        /// <summary>Из Download те, что раньше стояли в игре, а теперь пропали. Остальные отсутствующие новые.</summary>
        public readonly List<GameFile> Lost = new List<GameFile>();
        /// <summary>Файлы, которые заменил игрок или сборка, хотя Arizona их не меняла. Это не обновление, см. GameUpdate.LeaveReplaced.</summary>
        public readonly List<GameFile> Replaced = new List<GameFile>();
        public int Checked;
        public long Size { get { return Unique.Sum(f => f.Size); } }
        /// <summary>Одинаковые файлы скачиваются один раз.</summary>
        public IEnumerable<GameFile> Unique { get { return Download.GroupBy(f => f.Hash.ToLowerInvariant()).Select(g => g.First()); } }
        /// <summary>Отпечаток обновления: по нему скрытое сообщение не появляется снова.</summary>
        public string Signature
        {
            get { return FileCheck.Fingerprint(Download.Select(f => f.Target.ToLowerInvariant() + "|" + f.Hash.ToLowerInvariant())); }
        }
    }

    /// <summary>Полная сверка для починки и сброса: содержимое читается у всех файлов, даже если размер и время совпали.</summary>
    public sealed class FullCheck
    {
        /// <summary>Сброс: вернуть и те файлы, которые игрок выключил припиской .disabled.</summary>
        public bool WithDisabled;
        /// <summary>Сколько байт проверено и сколько всего. Может остановить сверку, бросив OperationCanceledException.</summary>
        public Action<long, long> Progress = (done, all) => { };
    }

    /// <summary>Строка о загрузке: сколько готово, скорость и сколько осталось. Скорость считается за последние десять секунд.</summary>
    public sealed class DownloadText
    {
        private readonly long size;
        private readonly Func<double> clock;
        private readonly Queue<KeyValuePair<double, long>> marks = new Queue<KeyValuePair<double, long>>();
        private double last = -1;

        /// <param name="seconds">Часы в секундах. Проверки подставляют свои.</param>
        public DownloadText(long total, Func<double> seconds = null)
        {
            size = total;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            clock = seconds ?? (() => watch.Elapsed.TotalSeconds);
        }

        /// <returns>null, если обновлять строку ещё рано.</returns>
        public string Next(long done)
        {
            var now = clock();
            if (last >= 0 && now - last < 0.5 && done < size) return null;
            last = now;
            marks.Enqueue(new KeyValuePair<double, long>(now, done));
            while (now - marks.Peek().Key > 10) marks.Dequeue();
            var first = marks.Peek();
            var text = Megabytes(done) + L.T(" из ") + Megabytes(size) + L.T(" МБ");
            if (now - first.Key < 3 || done >= size) return text;
            var speed = (done - first.Value) / (now - first.Key); // байт в секунду
            if (speed < 1000) return text + L.T(", жду ответа сервера");
            var minutes = (long)Math.Ceiling((size - done) / speed / 60);
            return text + ", " + (speed * 8 / 1000000).ToString("0.#") + L.T(" Мбит/с, осталось ") + (minutes < 60 ? minutes + L.T(" мин") : minutes / 60 + L.T(" ч ") + minutes % 60 + L.T(" мин"));
        }

        private static long Megabytes(long bytes) { return (bytes + 999999) / 1000000; }
    }

    public static class GameUpdate
    {
        public const string StageFolder = "update", BackupFolder = "replaced";
        private const string OldMark = ".update-old", DisabledMark = ".disabled";
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // ---------- Список ----------

        /// <param name="tag">Вариант графики: у деревьев и оружия в списке по два файла.</param>
        public static List<GameFile> Parse(string manifestJson, string tag)
        {
            var root = Json.Parse(manifestJson);
            object data;
            if (root == null || !root.TryGetValue("data", out data) || !(data is object[])) throw new FormatException(L.T("Список файлов в неизвестном формате"));
            var files = new List<GameFile>();
            Walk((object[])data, "", tag, files);
            return files;
        }

        private static void Walk(object[] items, string folder, string tag, List<GameFile> files)
        {
            foreach (var item in items.OfType<Dictionary<string, object>>())
            {
                string name = FileCheck.Text(item, "name"), type = FileCheck.Text(item, "type");
                if (!FileCheck.IsSafeName(name) || type == "delete") continue;
                object v;
                if (item.TryGetValue("data", out v) && v is object[]) { Walk((object[])v, Path.Combine(folder, name), tag, files); continue; }

                var installAs = FileCheck.Text(item, "install_as") ?? name;
                var variant = FileCheck.Text(item, "variant_tag");
                var hash = FileCheck.Text(item, "hash");
                long size = Number(item, "size"), date = Number(item, "date_change");
                if ((variant != null && variant != tag) || !FileCheck.IsSafeName(installAs) || !IsMd5(hash) || size < 0) continue;
                files.Add(new GameFile
                {
                    Target = Path.Combine(folder, installAs), Type = type, Hash = hash, Size = size, Date = date,
                    UrlPath = string.Join("/", Path.Combine(folder, name).Split('\\').Select(Uri.EscapeDataString))
                });
            }
        }

        private static long Number(Dictionary<string, object> item, string key)
        {
            object v;
            return item.TryGetValue(key, out v) && (v is int || v is long) ? Convert.ToInt64(v) : -1;
        }

        /// <summary>
        /// Все имена из списка, даже те, что для этой игры не нужны или записаны с ошибкой.
        /// Сброс считает лишним только то, чего здесь нет.
        /// </summary>
        public static HashSet<string> Names(string manifestJson)
        {
            var root = Json.Parse(manifestJson);
            object data;
            if (root == null || !root.TryGetValue("data", out data) || !(data is object[])) throw new FormatException(L.T("Список файлов в неизвестном формате"));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddNames((object[])data, "", names);
            return names;
        }

        private static void AddNames(object[] items, string folder, HashSet<string> names)
        {
            foreach (var item in items.OfType<Dictionary<string, object>>())
            {
                if (FileCheck.Text(item, "type") == "delete") continue; // такого файла в игре быть и не должно
                object v;
                foreach (var name in new[] { FileCheck.Text(item, "name"), FileCheck.Text(item, "install_as") }.Where(FileCheck.IsSafeName))
                    if (item.TryGetValue("data", out v) && v is object[]) AddNames((object[])v, Path.Combine(folder, name), names);
                    else names.Add(Path.Combine(folder, name));
            }
        }

        // Сумма служит ещё и именем файла в папке update, поэтому ничего лишнего в ней быть не должно.
        private static bool IsMd5(string hash)
        {
            return hash != null && hash.Length == 32 && hash.All(Uri.IsHexDigit);
        }

        // ---------- Сверка ----------

        /// <summary>Находит, что нужно скачать. Совпавшие файлы записывает в installed. Игру не меняет.</summary>
        /// <param name="full">Полная сверка или null, если достаточно размера и времени.</param>
        public static UpdatePlan Check(List<GameFile> files, string game, Dictionary<string, string> installed, FullCheck full = null)
        {
            var plan = new UpdatePlan();
            long seen = 0, all = files.Sum(f => f.Size);
            foreach (var f in files)
            {
                if (full != null) full.Progress(seen, all);
                seen += f.Size;
                plan.Checked++;
                var path = Path.Combine(game, f.Target);
                if (!File.Exists(path))
                {
                    if ((full != null && full.WithDisabled) || !File.Exists(path + DisabledMark)) // выключенный игроком файл не возвращаем
                    {
                        plan.Download.Add(f);
                        if (installed.ContainsKey(Key(f))) plan.Lost.Add(f);
                    }
                    continue;
                }
                if (f.Type == "res") // такие файлы предназначены для правки, официальный лаунчер их тоже не обновляет
                {
                    if (full != null && !IsSame(path, f.Size, f.Date, f.Hash, true)) plan.Editable.Add(f);
                    continue;
                }
                if (IsSame(path, f.Size, f.Date, f.Hash, full != null)) { installed[Key(f)] = f.Mark; continue; }

                var original = IsOriginal(path, f, installed, full != null);
                if (!original && FileCheck.IsUserFile(path)) { plan.KeptFiles.Add(f); continue; }
                plan.Download.Add(f);
                if (!original) plan.Own.Add(f);
            }
            return plan;
        }

        /// <summary>
        /// Отделяет моды от обновления. Если лаунчер помнит, что в игре уже стоял нынешний официальный файл, значит, новой версии
        /// не было, а файл заменил игрок или сборка: такой остаётся. Если Arizona выпустила новую версию, файл обновится, а копия сохранится.
        /// Программы и пустые файлы остаются в списке обновления: их чаще портит вирус, антивирус или сбой диска, чем меняет игрок.
        /// </summary>
        public static void LeaveReplaced(UpdatePlan plan, string game, Dictionary<string, string> installed)
        {
            foreach (var f in plan.Own.ToList())
            {
                string mark;
                if (FileCheck.IsCode(f.Target) || !installed.TryGetValue(Key(f), out mark)) continue;
                if (!mark.EndsWith("|" + f.Hash, StringComparison.OrdinalIgnoreCase) || new FileInfo(Path.Combine(game, f.Target)).Length == 0) continue;
                plan.Own.Remove(f);
                plan.Download.Remove(f);
                plan.Replaced.Add(f);
            }
        }

        /// <summary>Изменённые файлы res: они предназначены для правки, и обычная сверка их пропускает.</summary>
        public static List<GameFile> Edited(IEnumerable<GameFile> files, string game)
        {
            return files.Where(f => f.Type == "res" && File.Exists(Path.Combine(game, f.Target)) && !FileCheck.Md5(Path.Combine(game, f.Target)).Equals(f.Hash, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>
        /// Размер и время совпали: файл тот же. Если отличается только время, сверяется содержимое.
        /// Программы сверяются по содержимому всегда. Две секунды разницы допускают флешки с FAT.
        /// </summary>
        private static bool IsSame(string path, long size, long date, string hash, bool full)
        {
            var info = new FileInfo(path);
            if (info.Length != size) return OldCasing.IsOurs(path, hash);
            if (!full && !FileCheck.IsCode(path) && Math.Abs((info.LastWriteTimeUtc - Epoch).TotalSeconds - date) <= 2) return true;
            try { return FileCheck.Md5(path).Equals(hash, StringComparison.OrdinalIgnoreCase) || OldCasing.IsOurs(path, hash); }
            catch (IOException e)
            {
                var code = e.HResult & 0xFFFF;
                if (full && (code == 23 || code == 1117)) return false; // диск не смог прочитать файл: значит, он повреждён
                throw;
            }
        }

        /// <summary>Это прежний официальный файл, который игрок не менял.</summary>
        private static bool IsOriginal(string path, GameFile f, Dictionary<string, string> installed, bool full = false)
        {
            string mark;
            if (!installed.TryGetValue(Key(f), out mark)) return false;
            var p = mark.Split('|');
            long size, date;
            return p.Length == 3 && long.TryParse(p[0], out size) && long.TryParse(p[1], out date) && IsSame(path, size, date, p[2], full);
        }

        private static string Key(GameFile f) { return f.Target.ToLowerInvariant(); }

        public static string InstalledPath(string launcher, Project project)
        {
            return Path.Combine(launcher, "installed-" + project.Id + ".json");
        }

        /// <summary>У каждой сборки в папке builds своя запись: версии файлов у них могут отличаться.</summary>
        public static string InstalledPath(string launcher, Project project, string game)
        {
            var folder = Path.GetFullPath(game).TrimEnd('\\');
            var own = Path.GetFullPath(Path.Combine(launcher, Builds.FolderName));
            if (!own.Equals(Path.GetDirectoryName(folder), StringComparison.OrdinalIgnoreCase)) return InstalledPath(launcher, project);
            var name = Path.GetFileName(folder);
            if (name.EndsWith(Builds.Unfinished, StringComparison.Ordinal)) name = name.Substring(0, name.Length - Builds.Unfinished.Length);
            return Path.Combine(launcher, "installed-" + name + ".json");
        }

        public static Dictionary<string, string> LoadInstalled(string path)
        {
            try
            {
                if (File.Exists(path))
                    return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, string>>(File.ReadAllText(path, Encoding.UTF8)) ?? new Dictionary<string, string>();
            }
            // Без этого файла обновление работает осторожнее: сохраняет копии и не трогает настройки.
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (IOException) { }
            return new Dictionary<string, string>();
        }

        public static void SaveInstalled(string path, Dictionary<string, string> installed)
        {
            FileList.Save(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(installed), path);
        }

        // ---------- Скачивание ----------

        private static string Staged(string stage, GameFile f) { return Path.Combine(stage, f.Hash.ToLowerInvariant()); }

        /// <summary>Скачано раньше, но ещё не установлено.</summary>
        public static bool IsStaged(string stage, GameFile f)
        {
            var info = new FileInfo(Staged(stage, f));
            return info.Exists && info.Length == f.Size && FileCheck.Md5(info.FullName).Equals(f.Hash, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Сколько файлов скачивается одновременно.</summary>
        public const int Connections = 6;
        private const int Attempts = 6;

        /// <summary>
        /// Скачивает файлы в несколько потоков. Недокачанное остаётся в папке и в следующий раз продолжается с того же места.
        /// </summary>
        /// <param name="progress">Сколько байт готово. Может остановить скачивание, бросив OperationCanceledException.</param>
        public static async Task DownloadAsync(List<GameFile> missing, string baseUrl, string stage, Action<long> progress)
        {
            Directory.CreateDirectory(stage);
            // Сначала большие: иначе в конце один большой файл качался бы в одиночку.
            var queue = new ConcurrentQueue<GameFile>(missing.OrderByDescending(f => f.Size));
            var gate = new object();
            Exception failure = null;
            long total = 0;
            Action<long> add = n =>
            {
                lock (gate)
                {
                    if (failure != null) throw new OperationCanceledException(); // другой поток уже остановился
                    total += n;
                    progress(total);
                }
            };
            Func<Task> worker = async () =>
            {
                GameFile f;
                while (queue.TryDequeue(out f))
                    try { await FetchAsync(f, baseUrl, stage, add).ConfigureAwait(false); }
                    catch (Exception e)
                    {
                        lock (gate) if (failure == null) failure = e;
                        return;
                    }
            };
            await Task.WhenAll(Enumerable.Range(0, Connections).Select(i => worker())).ConfigureAwait(false);
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private static async Task FetchAsync(GameFile f, string baseUrl, string stage, Action<long> add)
        {
            var part = Staged(stage, f) + ".part";
            long counted = 0;
            Action<long> seen = n =>
            {
                var more = n - counted;
                counted = n;
                add(more);
            };
            int failures = 0, spoiled = 0;
            while (true)
            {
                var before = Length(part);
                try
                {
                    await Net.DownloadAsync(baseUrl + f.UrlPath, part, f.Size, seen, true).ConfigureAwait(false);
                    if (FileCheck.Md5(part).Equals(f.Hash, StringComparison.OrdinalIgnoreCase)) break;
                    File.Delete(part);
                    spoiled++;
                    throw new IOException(f.Target + L.T(" скачался с ошибкой, контрольная сумма не совпала"));
                }
                catch (Exception e)
                {
                    // Обрыв связи посреди большой загрузки не редкость. Пока файл хоть немного продвигается, попытки не кончаются.
                    var temporary = e is IOException || e is TaskCanceledException || e is System.Net.Http.HttpRequestException;
                    failures = Length(part) > before ? 1 : failures + 1;
                    if (!temporary || failures == Attempts || spoiled == 3) throw;
                }
                for (var i = 0; i < Math.Min(1 << (failures - 1), 15); i++)
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    add(0); // во время ожидания загрузку тоже можно остановить
                }
            }
            File.Delete(Staged(stage, f));
            File.Move(part, Staged(stage, f));
        }

        /// <summary>Сколько байт из этих файлов уже скачано, но ещё не до конца.</summary>
        public static long StartedSize(string stage, IEnumerable<GameFile> files)
        {
            return files.Sum(f => Math.Min(f.Size, Length(Staged(stage, f) + ".part")));
        }

        private static long Length(string path) { return File.Exists(path) ? new FileInfo(path).Length : 0; }

        // ---------- Установка ----------

        /// <summary>Ставит скачанное. Если что-то не вышло, возвращает прежние файлы.</summary>
        /// <param name="backup">Сюда попадут файлы, которые изменил игрок.</param>
        public static void Install(UpdatePlan plan, string game, string stage, string backup, Dictionary<string, string> installed)
        {
            var bad = plan.Unique.FirstOrDefault(f => !IsStaged(stage, f));
            if (bad != null) throw new IOException(L.T("не скачан файл ") + bad.Target);

            var done = new List<GameFile>();
            var moved = new List<GameFile>();
            try
            {
                // Сама игра ставится последней: пока её файла нет, лаунчер не примет недоставленную папку за готовую.
                foreach (var f in plan.Download.OrderBy(x => x.Target.Equals(Launch.GameExe, StringComparison.OrdinalIgnoreCase)))
                {
                    var target = Path.Combine(game, f.Target);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (File.Exists(target))
                    {
                        File.SetAttributes(target, FileAttributes.Normal); // «только чтение» помешало бы заменить файл
                        File.Move(target, target + OldMark);
                        moved.Add(f);
                    }
                    done.Add(f);
                    // Один скачанный файл может быть нужен в нескольких местах.
                    if (plan.Download.Count(x => x.Hash.Equals(f.Hash, StringComparison.OrdinalIgnoreCase)) > 1) File.Copy(Staged(stage, f), target);
                    else File.Move(Staged(stage, f), target);
                    if (f.Date >= 0) File.SetLastWriteTimeUtc(target, Epoch.AddSeconds(f.Date));
                }
            }
            catch
            {
                foreach (var f in done)
                {
                    var target = Path.Combine(game, f.Target);
                    if (!File.Exists(target)) continue;
                    if (File.Exists(Staged(stage, f))) File.Delete(target); else File.Move(target, Staged(stage, f));
                }
                foreach (var f in moved) File.Move(Path.Combine(game, f.Target) + OldMark, Path.Combine(game, f.Target));
                throw;
            }

            foreach (var f in moved) PutAway(game, f, plan.Own.Contains(f), backup);
            foreach (var f in plan.Download) installed[Key(f)] = f.Mark;
            Directory.Delete(stage, true);
        }

        /// <summary>
        /// Если прошлую установку прервали, например выключили компьютер, рядом с игрой остались прежние файлы.
        /// Возвращает их на место, а лишние убирает.
        /// </summary>
        public static void Recover(List<GameFile> files, string game, string backup, Dictionary<string, string> installed)
        {
            foreach (var f in files)
            {
                var target = Path.Combine(game, f.Target);
                if (!File.Exists(target + OldMark)) continue;
                if (!File.Exists(target)) File.Move(target + OldMark, target);
                else PutAway(game, f, !IsOriginal(target + OldMark, f, installed), backup);
            }
        }

        private static void PutAway(string game, GameFile f, bool own, string backup)
        {
            var old = Path.Combine(game, f.Target) + OldMark;
            if (own)
            {
                var copy = Path.Combine(backup, f.Target);
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                if (!File.Exists(copy)) { File.Move(old, copy); return; }
            }
            File.Delete(old);
        }
    }
}
