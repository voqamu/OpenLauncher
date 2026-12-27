// Сборки: несколько папок с игрой, у каждой свои моды, скрипты и текстуры.
//   1. Сборка это название и папка. Какая выбрана, хранится там же, где и раньше: в GameFolders из settings.json.
//      Поэтому ярлыки, починка, наборы скриптов и разбор вылетов работают с ней без изменений.
//   2. Список лежит в builds.json рядом с лаунчером. «Убрать из списка» не удаляет ни одного файла игры.
//   3. Копии лежат в папке builds рядом с лаунчером, поэтому лаунчер сам их обновляет.
//
// Обычная сборка хранит только свои отличия, см. Swap.cs. Здесь список сборок и полные копии, для рискованных модов.
//
// Полная копия и правда полная. Жёсткие ссылки Windows сэкономили бы место, но у них общее содержимое: мод, записанный в файл
// копии, изменил бы и основную игру. Это проверено, и копия как раз нужна, чтобы такого не случилось.
//
// Копируется сначала в папку с окончанием .part, и только готовая получает настоящее имя.
// Если компьютер выключился посередине, недоделанная папка убирается при следующем копировании.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    public sealed class GameBuild
    {
        public const int MaxName = 40;

        public string Project { get; set; }
        public string Name { get; set; }
        /// <summary>Папка игры в том же виде, что и в настройках, см. Portable.ToSaved.</summary>
        public string Folder { get; set; }

        /// <summary>Есть только у лёгких сборок, см. Swap.cs: у них общая папка игры. null, если у сборки своя папка.</summary>
        public string Id { get; set; }
        /// <summary>Из лёгких сборок одной игры сейчас в ней стоит эта.</summary>
        public bool Active { get; set; }

        /// <summary>Та же самая сборка.</summary>
        public bool Is(GameBuild other) { return Folder.Equals(other.Folder, StringComparison.OrdinalIgnoreCase) && string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Полный путь или null, если игры там сейчас нет, например диск отключён.</summary>
        public string Find(string launcher) { return Portable.FromSaved(Folder, launcher); }
    }

    public static class Builds
    {
        public const string FileName = "builds.json", FolderName = "builds";
        internal const string Unfinished = ".part";

        // ---------- Список ----------

        /// <summary>Сборки проекта. Нынешняя игра есть в списке всегда, даже если её ещё не записывали.</summary>
        /// <param name="current">Папка нынешней игры или null.</param>
        public static List<GameBuild> List(string launcher, Project project, string current)
        {
            var all = ReadAll(launcher).Where(b => b.Project == project.Id).ToList();
            if (current != null && !all.Any(b => IsIn(b, current, launcher)))
                all.Insert(0, new GameBuild { Project = project.Id, Name = FreeName(all, all.Count == 0 ? L.T("Основная") : L.T("Сборка")), Folder = Portable.ToSaved(current, launcher) });
            return all;
        }

        /// <summary>Сборка сейчас стоит в этой папке.</summary>
        public static bool IsAt(GameBuild build, string game, string launcher) { return IsIn(build, game, launcher) && (build.Id == null || build.Active); }

        /// <summary>Какая из лёгких сборок стоит в игре. null, если их у этой игры нет.</summary>
        /// <param name="saved">Папка в том же виде, что и в настройках.</param>
        public static string ActiveId(string launcher, string saved)
        {
            return ReadAll(launcher).Where(b => b.Id != null && b.Active && b.Folder.Equals(saved, StringComparison.OrdinalIgnoreCase)).Select(b => b.Id).FirstOrDefault();
        }

        /// <summary>Записывает, какая лёгкая сборка теперь стоит в игре.</summary>
        public static void SetActive(string launcher, string project, string saved, string id)
        {
            var all = ReadAll(launcher);
            var mine = all.Where(b => b.Id != null && b.Project == project && b.Folder.Equals(saved, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!mine.Any(b => b.Id == id))
            {
                var lost = new GameBuild { Project = project, Folder = saved, Id = id, Name = FreeName(all.Where(b => b.Project == project), L.T("Сборка")) }; // список испортили или удалили, а сборка цела
                all.Add(lost);
                mine.Add(lost);
            }
            foreach (var b in mine) b.Active = b.Id == id;
            Write(launcher, all);
        }

        /// <summary>Папка игры у сборки именно эта.</summary>
        public static bool IsIn(GameBuild build, string game, string launcher)
        {
            return game != null && Portable.ToSaved(game, launcher).Equals(build.Folder, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Записывает сборки одного проекта. Сборки другого остаются как были.</summary>
        public static void Save(string launcher, Project project, List<GameBuild> builds)
        {
            var all = ReadAll(launcher).Where(b => b.Project != project.Id).Concat(builds).ToList();
            Write(launcher, all);
        }

        private static void Write(string launcher, List<GameBuild> all)
        {
            SmallFile.Write(Path.Combine(launcher, FileName), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(all));
        }

        private static List<GameBuild> ReadAll(string launcher)
        {
            var path = Path.Combine(launcher, FileName);
            if (!File.Exists(path)) return new List<GameBuild>();
            List<GameBuild> all = null;
            var text = File.ReadAllText(path);
            try { all = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<GameBuild>>(text); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (all == null)
            {
                File.Copy(path, path + ".bad", true); // испорчен: копия остаётся, начинаем заново. Сами игры на месте
                return new List<GameBuild>();
            }
            all.RemoveAll(b => b == null || b.Project == null || string.IsNullOrWhiteSpace(b.Name) || string.IsNullOrWhiteSpace(b.Folder) || (b.Id != null && !FileCheck.IsSafeName(b.Id)));
            return all;
        }

        /// <summary>Почему такое название не подходит. null, если подходит.</summary>
        /// <param name="old">Сборка, которую переименовывают, или null.</param>
        public static string Problem(IEnumerable<GameBuild> builds, string name, GameBuild old)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return L.T("Введите название.");
            if (name.Length > GameBuild.MaxName) return L.T("Название длиннее {0} символов.", GameBuild.MaxName);
            return builds.Any(b => b != old && b.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ? L.T("Сборка с таким названием уже есть.") : null;
        }

        public static string FreeName(IEnumerable<GameBuild> builds, string wanted)
        {
            var name = wanted.Trim();
            if (name.Length > GameBuild.MaxName) name = name.Substring(0, GameBuild.MaxName).Trim();
            if (name.Length == 0) name = L.T("Сборка");
            var free = name;
            for (var i = 2; Problem(builds, free, null) != null; i++)
            {
                var tail = " " + i;
                free = (name.Length + tail.Length > GameBuild.MaxName ? name.Substring(0, GameBuild.MaxName - tail.Length) : name) + tail;
            }
            return free;
        }

        // ---------- Папки ----------

        /// <summary>Свободная папка для новой сборки. Название в неё не входит: игра старая и понимает не все буквы.</summary>
        public static string NewFolder(string launcher, Project project)
        {
            var root = Path.Combine(launcher, FolderName);
            for (var i = 2; ; i++)
            {
                var path = Path.Combine(root, project.Id + "-" + i);
                if (!Directory.Exists(path) && !File.Exists(path)) return path;
            }
        }

        /// <summary>Убирает то, что осталось от прерванного копирования. Готовые сборки так не называются.</summary>
        public static void RemoveUnfinished(string launcher)
        {
            var root = Path.Combine(launcher, FolderName);
            if (!Directory.Exists(root)) return;
            foreach (var p in Project.All)
                foreach (var folder in Directory.GetDirectories(root, p.Id + "-*" + Unfinished))
                    if (folder.EndsWith(Unfinished, StringComparison.Ordinal) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0) Discard(folder);
        }

        /// <summary>Удаляет недоделанную папку. Она создана лаунчером и с игрой ещё не связана.</summary>
        public static void Discard(string folder)
        {
            if (!folder.EndsWith(Unfinished, StringComparison.Ordinal)) throw new ArgumentException(folder);
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(folder, true);
        }

        // ---------- Копия ----------

        /// <summary>Что копировать: пути от папки игры и общий размер.</summary>
        public sealed class CopyPlan
        {
            public string Source;
            public readonly List<string> Files = new List<string>(), Folders = new List<string>();
            public long Size;
        }

        /// <summary>Журналы относятся к прошлым играм, в копии они только запутали бы разбор вылета.</summary>
        internal static bool IsJournal(string target)
        {
            return target.StartsWith("crashlog\\", StringComparison.OrdinalIgnoreCase) || target.StartsWith("logs\\", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(target).Equals(".log", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(target, @"\A(cef\\)?![^\\]*\.txt\z", RegexOptions.IgnoreCase);
        }

        /// <param name="take">Какие файлы брать, или null, если все.</param>
        public static CopyPlan PlanCopy(string game, string launcher, Func<string, bool> take = null)
        {
            var plan = new CopyPlan { Source = Path.GetFullPath(game).TrimEnd('\\') };
            if (Path.GetPathRoot(plan.Source).TrimEnd('\\').Equals(plan.Source, StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("игра лежит прямо в корне диска, рядом могут быть чужие файлы"));
            if ((Path.GetFullPath(launcher).TrimEnd('\\') + "\\").StartsWith(plan.Source + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("лаунчер лежит внутри папки игры. Перенесите его в отдельную папку"));
            Walk(plan, "", take ?? (f => true));
            if (take != null) // пустые папки от скриптов в чистой игре ни к чему
            {
                var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in plan.Files) for (var d = Path.GetDirectoryName(f); !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d)) needed.Add(d);
                plan.Folders.RemoveAll(d => !needed.Contains(d));
            }
            return plan;
        }

        private static void Walk(CopyPlan plan, string relative, Func<string, bool> take)
        {
            var folder = new DirectoryInfo(Path.Combine(plan.Source, relative));
            if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(L.T("папка {0} это ссылка в другое место, такую игру лаунчер не копирует", folder.Name));
            foreach (var f in folder.GetFiles())
            {
                var target = Path.Combine(relative, f.Name);
                if (IsJournal(target) || !take(target)) continue;
                if ((f.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(L.T("файл {0} это ссылка в другое место, такую игру лаунчер не копирует", target));
                plan.Files.Add(target);
                plan.Size += f.Length;
            }
            foreach (var d in folder.GetDirectories())
            {
                plan.Folders.Add(Path.Combine(relative, d.Name));
                Walk(plan, Path.Combine(relative, d.Name), take);
            }
        }

        /// <summary>Копирует файлы в новую папку. Исходную игру только читает.</summary>
        /// <param name="to">Папка с окончанием .part, её ещё не должно быть.</param>
        /// <param name="progress">Сколько байт готово. Может остановить копирование, бросив OperationCanceledException.</param>
        public static void Copy(CopyPlan plan, string to, Action<long> progress)
        {
            if (!to.EndsWith(Unfinished, StringComparison.Ordinal) || Directory.Exists(to)) throw new ArgumentException(to);
            var tooLong = plan.Files.FirstOrDefault(f => Path.Combine(to, f).Length >= 260);
            if (tooLong != null) throw new IOException(L.T("путь к лаунчеру слишком длинный для копии, перенесите его ближе к корню диска"));
            Directory.CreateDirectory(to);
            foreach (var d in plan.Folders) Directory.CreateDirectory(Path.Combine(to, d));
            long done = 0;
            // Сама игра последней: папка без неё за готовую не считается.
            foreach (var f in plan.Files.OrderBy(x => x.Equals(Launch.GameExe, StringComparison.OrdinalIgnoreCase)))
            {
                var before = done;
                var target = Path.Combine(to, f);
                CopyFile(Path.Combine(plan.Source, f), target, n => progress(before + n));
                File.SetAttributes(target, FileAttributes.Normal);
                done += new FileInfo(target).Length;
                progress(done);
            }
        }

        /// <summary>Даёт готовой папке настоящее имя.</summary>
        public static void Finish(string unfinished, string folder)
        {
            if (!Launch.HasGame(unfinished)) throw new IOException(L.T("в копии нет {0}. Возможно, её убрал антивирус", Launch.GameExe));
            Directory.Move(unfinished, folder);
        }

        // CopyFileEx вместо File.Copy: большой файл можно остановить посередине. Время изменения сохраняется, по нему сверяются обновления.
        private static void CopyFile(string from, string to, Action<long> progress)
        {
            Exception stopped = null;
            ProgressRoutine routine = (size, done, a, b, stream, reason, source, target, data) =>
            {
                try { progress(done); return 0; }
                catch (Exception e) { stopped = e; return 1; } // исключение нельзя пропускать через Windows
            };
            var cancel = false;
            var ok = CopyFileExW(from, to, routine, IntPtr.Zero, ref cancel, 1); // 1: не заменять существующий файл
            var error = Marshal.GetLastWin32Error();
            GC.KeepAlive(routine);
            if (stopped != null) throw new OperationCanceledException(stopped.Message, stopped);
            if (!ok) throw new IOException(Path.GetFileName(from) + ": " + new Win32Exception(error).Message, unchecked((int)0x80070000) | error);
        }

        private delegate uint ProgressRoutine(long size, long done, long streamSize, long streamDone, uint stream, uint reason, IntPtr source, IntPtr target, IntPtr data);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool CopyFileExW(string from, string to, ProgressRoutine progress, IntPtr data, ref bool cancel, uint flags);
    }
}
