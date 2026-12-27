// Библиотеки скриптов: чего не хватает и как положить на место.
//
// Скрипт называет библиотеку строкой require('имя'), а MoonLoader ищет её в папке moonloader\lib:
//   lib\имя.lua, lib\имя\init.lua, то же с .luac, lib\имя.dll. Точка в имени означает вложенную папку.
// Лаунчер ищет по тем же правилам. Имена, которые скрипт собирает на ходу, так узнать нельзя.
// В интернете библиотеки лаунчер не ищет: по одному имени легко получить чужой файл. Известные он скачивает сам, см. LibrarySetup.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenLauncher
{
    /// <summary>Библиотеки, которые называет скрипт.</summary>
    public sealed class Requirements
    {
        /// <summary>Без них скрипт не запустится.</summary>
        public readonly List<string> Needed = new List<string>();
        /// <summary>Скрипт сам проверяет, есть ли они: pcall(require, 'имя').</summary>
        public readonly List<string> Optional = new List<string>();
        /// <summary>Другие скрипты: import('имя').</summary>
        public readonly List<string> Imports = new List<string>();
        /// <summary>Что перечислил автор: script_dependencies('SAMPFUNCS ^5.3'). MoonLoader это только показывает.</summary>
        public readonly List<string> Dependencies = new List<string>();
        /// <summary>Наименьшая подходящая версия MoonLoader: script_moonloader(026). 0, если не указана.</summary>
        public int MoonLoader;
    }

    public static class Libraries
    {
        public const string FolderName = "lib";
        private static readonly string[] Extensions = { ".lua", ".luac", ".dll" };

        /// <summary>Есть в самом Lua и в MoonLoader, файлов для них не бывает.</summary>
        private static readonly HashSet<string> BuiltIn = new HashSet<string>(StringComparer.Ordinal)
        {
            "ffi", "bit", "jit", "string", "table", "math", "os", "io", "debug", "package", "coroutine", "_G",
            "table.new", "table.clear", "string.buffer", "inicfg", "memory"
        };

        // ---------- Что нужно скрипту ----------

        /// <summary>Читает код как Lua: комментарии и тексты в кавычках не считаются.</summary>
        public static Requirements Parse(string code)
        {
            var found = new Requirements();
            var tokens = Tokens(code);
            for (var i = 0; i < tokens.Count; i++)
            {
                ReadDirective(tokens, i, found);
                if (tokens[i] != "require" || (i > 0 && (tokens[i - 1] == "." || tokens[i - 1] == ":" || tokens[i - 1] == "function"))) continue;
                var next = i + 1;
                var passed = next < tokens.Count && tokens[next] == ","; // pcall(require, 'имя')
                if (next < tokens.Count && (passed || tokens[next] == "(")) next++;
                if (next >= tokens.Count || tokens[next][0] != '"') continue;
                if (next + 1 < tokens.Count && tokens[next + 1] == "..") continue; // имя собирается на ходу
                var name = tokens[next].Substring(1);
                if (name.Length == 0 || BuiltIn.Contains(name) || name.StartsWith("jit.")) continue;
                var list = passed || InsidePcall(tokens, i) ? found.Optional : found.Needed;
                if (!list.Contains(name)) list.Add(name);
            }
            found.Optional.RemoveAll(found.Needed.Contains);
            return found;
        }

        /// <summary>import, script_dependencies и script_moonloader, как они описаны на wiki.blast.hk.</summary>
        private static void ReadDirective(List<string> tokens, int at, Requirements found)
        {
            var word = tokens[at];
            if (word != "import" && word != "script_dependencies" && word != "script_moonloader") return;
            if (at > 0 && (tokens[at - 1] == "." || tokens[at - 1] == ":" || tokens[at - 1] == "function")) return;
            var i = at + 1;
            if (i < tokens.Count && tokens[i] == "(") i++;
            if (i >= tokens.Count) return;
            if (word == "script_moonloader")
            {
                int version;
                if (int.TryParse(tokens[i], out version)) found.MoonLoader = Math.Max(found.MoonLoader, version); // 021 значит 21
                return;
            }
            var list = word == "import" ? found.Imports : found.Dependencies;
            for (; i < tokens.Count && tokens[i][0] == '"'; i += 2)
            {
                var name = tokens[i].Substring(1).Trim();
                var next = i + 1 < tokens.Count ? tokens[i + 1] : "";
                if (next != ".." && name.Length > 0 && !list.Contains(name)) list.Add(name);
                if (next != "," || word == "import") break;
            }
        }

        /// <summary>Стоит ли слово внутри ещё не закрытых скобок pcall(...): тогда ошибку скрипт обработает сам.</summary>
        private static bool InsidePcall(List<string> tokens, int at)
        {
            var closed = 0;
            for (var i = at - 1; i > 0 && i > at - 2000; i--)
            {
                if (tokens[i] == ")") closed++;
                else if (tokens[i] == "(" && --closed < 0)
                {
                    if (tokens[i - 1] == "pcall" || tokens[i - 1] == "xpcall") return true;
                    closed = 0; // вышли в скобки снаружи
                }
            }
            return false;
        }

        /// <summary>Слова и знаки Lua по порядку. Текст в кавычках записан как «"» и сам текст.</summary>
        private static List<string> Tokens(string code)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < code.Length)
            {
                var c = code[i];
                if (char.IsWhiteSpace(c) || c == '\uFEFF') { i++; continue; }
                if (c == '-' && i + 1 < code.Length && code[i + 1] == '-')
                {
                    i += 2;
                    string skipped;
                    if (LongText(code, ref i, out skipped)) continue;
                    while (i < code.Length && code[i] != '\n') i++;
                    continue;
                }
                string text;
                if (c == '[' && LongText(code, ref i, out text)) { tokens.Add("\"" + text); continue; }
                if (c == '"' || c == '\'')
                {
                    var value = new StringBuilder("\"");
                    for (i++; i < code.Length && code[i] != c && code[i] != '\n'; i++)
                    {
                        if (code[i] == '\\' && i + 1 < code.Length) i++;
                        value.Append(code[i]);
                    }
                    i++;
                    tokens.Add(value.ToString());
                    continue;
                }
                var start = i;
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    while (i < code.Length && (char.IsLetterOrDigit(code[i]) || code[i] == '_')) i++;
                    tokens.Add(code.Substring(start, i - start));
                    continue;
                }
                i += c == '.' && i + 1 < code.Length && code[i + 1] == '.' ? 2 : 1;
                tokens.Add(code.Substring(start, i - start));
            }
            return tokens;
        }

        /// <summary>Длинный текст или комментарий: [[...]], [=[...]=].</summary>
        private static bool LongText(string code, ref int i, out string text)
        {
            text = null;
            if (i >= code.Length || code[i] != '[') return false;
            var open = i + 1;
            while (open < code.Length && code[open] == '=') open++;
            if (open >= code.Length || code[open] != '[') return false;
            var close = "]" + new string('=', open - i - 1) + "]";
            var end = code.IndexOf(close, open + 1, StringComparison.Ordinal);
            text = end < 0 ? code.Substring(open + 1) : code.Substring(open + 1, end - open - 1);
            i = end < 0 ? code.Length : end + close.Length;
            return true;
        }

        /// <summary>«samp.events» в виде пути «samp\events» или null, если это не похоже на имя файла.</summary>
        private static string ToPath(string name)
        {
            var parts = name.Split('.', '/', '\\');
            return parts.All(FileCheck.IsSafeName) ? string.Join("\\", parts) : null;
        }

        /// <param name="scripts">Папка moonloader.</param>
        public static bool Exists(string name, string scripts)
        {
            var path = ToPath(name);
            if (path == null) return true; // странное имя: лучше промолчать, чем пугать зря
            foreach (var root in new[] { Path.Combine(scripts, FolderName), scripts })
            {
                var full = Path.Combine(root, path);
                if (Extensions.Any(e => File.Exists(full + e)) || File.Exists(Path.Combine(full, "init.lua")) || File.Exists(Path.Combine(full, "init.luac"))) return true;
                // Одна .dll может содержать и вложенные части: «a.b» внутри a.dll.
                if (path.Contains("\\") && File.Exists(Path.Combine(root, path.Split('\\')[0] + ".dll"))) return true;
            }
            return false;
        }

        /// <summary>null, если нужный скрипт есть и включён. Иначе его имя с пояснением.</summary>
        /// <param name="scripts">Папка moonloader.</param>
        public static string ImportProblem(string name, string scripts)
        {
            var path = name.Replace('/', '\\');
            if (!path.Split('\\').All(FileCheck.IsSafeName)) return null; // полный или необычный путь: лучше промолчать
            var places = new[] { scripts, Path.GetDirectoryName(scripts) }.SelectMany(r => new[] { "", ".lua", ".luac" }.Select(e => Path.Combine(r, path + e))).ToList();
            if (places.Any(File.Exists)) return null;
            return places.Any(p => File.Exists(p + Mods.Disabled)) ? name + L.T(" (выключен)") : name;
        }

        /// <summary>Программы из script_dependencies, которые можно узнать по файлу в папке игры.</summary>
        private static readonly Dictionary<string, string> Programs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "SAMPFUNCS", "SAMPFUNCS.asi" }, { "CLEO", "CLEO.asi" }, { "SAMP", "samp.dll" }, { "SA-MP", "samp.dll" }, { "SA:MP", "samp.dll" }
        };

        /// <summary>Есть ли программа: true, false или null, если по названию этого не узнать. Версия не проверяется.</summary>
        public static bool? HasProgram(string dependency, string game)
        {
            string file;
            return Programs.TryGetValue(Regex.Match(dependency, @"^[^\s<>=^~]+").Value, out file) ? File.Exists(Path.Combine(game, file)) : (bool?)null;
        }

        // ---------- Что лежит в архиве или папке ----------

        /// <summary>Откуда берётся библиотека: папка, архив .zip или один файл.</summary>
        public sealed class Source : IDisposable
        {
            private const int MostFiles = 5000;
            private const long MostBytes = 300000000;

            /// <summary>Пути через «\». Первая часть всегда имя папки или архива.</summary>
            public readonly List<string> Files = new List<string>();
            private readonly Dictionary<string, Action<string>> copy = new Dictionary<string, Action<string>>(StringComparer.OrdinalIgnoreCase);
            private ZipArchive archive;

            public static Source Open(string path)
            {
                var source = new Source();
                try
                {
                    if (Path.GetFileNameWithoutExtension(path).Equals("init", StringComparison.OrdinalIgnoreCase) && File.Exists(path)) path = Path.GetDirectoryName(path);
                    if (Directory.Exists(path)) source.ReadFolder(Path.GetFullPath(path).TrimEnd('\\'));
                    else if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) source.ReadZip(path);
                    else if (Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) source.Add(Path.GetFileName(path), new FileInfo(path).Length, to => File.Copy(path, to));
                    else throw new ArgumentException(L.T("подходят папка, архив .zip и файлы .lua, .luac, .dll. Архивы .rar и .7z сначала распакуйте"));
                    return source;
                }
                catch
                {
                    source.Dispose();
                    throw;
                }
            }

            private long total;

            private void Add(string name, long size, Action<string> write)
            {
                total += size;
                if (copy.Count >= MostFiles || total > MostBytes) throw new ArgumentException(L.T("слишком большая для библиотеки, выберите саму папку библиотеки"));
                if (copy.ContainsKey(name)) return;
                Files.Add(name);
                copy[name] = write;
            }

            private void ReadFolder(string folder)
            {
                var name = Path.GetFileName(folder);
                if (name.Length == 0) throw new ArgumentException(L.T("это целый диск, выберите папку библиотеки"));
                foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    var file = f;
                    Add(name + f.Substring(folder.Length), new FileInfo(f).Length, to => File.Copy(file, to));
                }
            }

            private void ReadZip(string path)
            {
                archive = ZipFile.OpenRead(path);
                var name = Path.GetFileNameWithoutExtension(path);
                foreach (var e in archive.Entries.Where(e => e.Name.Length > 0))
                {
                    var entry = e;
                    var inside = e.FullName.Replace('/', '\\');
                    if (inside.Split('\\').All(FileCheck.IsSafeName)) Add(name + "\\" + inside, e.Length, to => entry.ExtractToFile(to));
                }
            }

            public void Copy(string file, string target) { copy[file](target); }

            public void Dispose() { if (archive != null) archive.Dispose(); }
        }

        /// <summary>Одна библиотека, готовая к установке.</summary>
        public sealed class Library
        {
            public string Name;
            /// <summary>Файл в источнике и путь внутри lib.</summary>
            public readonly List<KeyValuePair<string, string>> Files = new List<KeyValuePair<string, string>>();
        }

        /// <summary>Находит в источнике библиотеки и то, как они должны называться.</summary>
        /// <param name="missing">Чего не хватает скриптам: помогает узнать нужную папку.</param>
        public static List<Library> Find(Source source, IEnumerable<string> missing)
        {
            var wanted = missing.Select(ToPath).Where(p => p != null)
                .Select(p => p.StartsWith(FolderName + "\\", StringComparison.OrdinalIgnoreCase) ? p.Substring(FolderName.Length + 1) : p).ToList();

            var ready = FromLibFolder(source);
            var exact = wanted.Select(w => FromName(source, w)).Where(l => l != null).GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (ready.Count > 0 && exact.All(e => ready.Any(r => r.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase)))) return ready;
            if (exact.Count > 0) return exact;
            var units = FromInit(source, wanted);
            return units.Count > 0 ? units : FromSingleFile(source);
        }

        /// <summary>В архиве уже есть папка lib, как в игре: берётся всё, что в ней.</summary>
        private static List<Library> FromLibFolder(Source source)
        {
            var units = InitFolders(source);
            var bases = source.Files.SelectMany(f =>
            {
                var parts = f.Split('\\');
                return Enumerable.Range(0, parts.Length - 1).Where(i => parts[i].Equals(FolderName, StringComparison.OrdinalIgnoreCase)).Take(1)
                    .Select(i => string.Join("\\", parts.Take(i + 1)) + "\\");
            }).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(b => !units.Any(u => b.StartsWith(u, StringComparison.OrdinalIgnoreCase))) // lib внутри самой библиотеки не считается
                .OrderBy(b => b.Count(c => c == '\\')).ToList();
            return bases.Count == 0 ? new List<Library>() : Group(source, bases[0], n => true);
        }

        /// <summary>Нужная скрипту библиотека, найденная по имени.</summary>
        private static Library FromName(Source source, string path)
        {
            var endings = Extensions.Select(e => path + e).Concat(new[] { path + "\\init.lua", path + "\\init.luac" }).ToList();
            var best = source.Files.SelectMany(f => endings.Where(e => f.Equals(e, StringComparison.OrdinalIgnoreCase) || f.EndsWith("\\" + e, StringComparison.OrdinalIgnoreCase)).Select(e => f.Substring(0, f.Length - e.Length)))
                .OrderBy(b => b.Count(c => c == '\\')).FirstOrDefault();
            if (best == null) return null;
            var first = path.Split('\\')[0];
            var library = Group(source, best, n => n.Equals(first, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
            if (library != null) Rename(library, first); // регистр букв как в скрипте
            return library;
        }

        /// <summary>Папки с init.lua, кроме вложенных друг в друга. Заканчиваются на «\».</summary>
        private static List<string> InitFolders(Source source)
        {
            var all = source.Files.Where(f => Regex.IsMatch(f, @"\\init\.luac?$", RegexOptions.IgnoreCase)).Select(f => f.Substring(0, f.LastIndexOf('\\') + 1)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return all.Where(a => !all.Any(b => b.Length < a.Length && a.StartsWith(b, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        private static List<Library> FromInit(Source source, List<string> wanted)
        {
            var found = new List<Library>();
            foreach (var folder in InitFolders(source))
            {
                var name = folder.TrimEnd('\\');
                var parent = name.Substring(0, name.LastIndexOf('\\') + 1);
                name = name.Substring(parent.Length);
                var library = Group(source, parent, n => n.Equals(name, StringComparison.OrdinalIgnoreCase)).First();
                // GitHub добавляет к имени папки название ветки, браузер к повторной загрузке номер.
                library.Files.RemoveAll(f => !f.Key.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
                Rename(library, Regex.Replace(name, @"(-main|-master)?(\s*\(\d+\))?$", "", RegexOptions.IgnoreCase));
                found.Add(library);
            }
            return found;
        }

        private static List<Library> FromSingleFile(Source source)
        {
            var code = source.Files.Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToList();
            if (code.Count != 1) return new List<Library>();
            var name = Path.GetFileName(code[0]);
            var library = new Library { Name = Path.GetFileNameWithoutExtension(name) };
            library.Files.Add(new KeyValuePair<string, string>(code[0], name));
            return new List<Library> { library };
        }

        /// <summary>Файлы внутри папки, собранные по первой части пути: «samp\events.lua» и «samp.lua» это одна библиотека samp.</summary>
        private static List<Library> Group(Source source, string root, Func<string, bool> pick)
        {
            var found = new Dictionary<string, Library>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in source.Files.Where(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase)))
            {
                var target = f.Substring(root.Length);
                var slash = target.IndexOf('\\');
                var name = slash >= 0 ? target.Substring(0, slash) : Path.GetFileNameWithoutExtension(target);
                if (!pick(name)) continue;
                Library library;
                if (!found.TryGetValue(name, out library)) found[name] = library = new Library { Name = name };
                library.Files.Add(new KeyValuePair<string, string>(f, target));
            }
            return found.Values.ToList();
        }

        private static void Rename(Library library, string name)
        {
            if (name.Length == 0) return;
            for (var i = 0; i < library.Files.Count; i++)
                library.Files[i] = new KeyValuePair<string, string>(library.Files[i].Key, name + library.Files[i].Value.Substring(library.Name.Length));
            library.Name = name;
        }

        // ---------- Установка ----------

        /// <summary>Библиотеки, распакованные во временную папку. Пока не вызван Install, игра не меняется.</summary>
        public sealed class Prepared : IDisposable
        {
            private readonly string temp, lib;
            public readonly List<Library> New = new List<Library>(), Same = new List<Library>(), Different = new List<Library>();

            /// <param name="scripts">Папка moonloader.</param>
            public Prepared(Source source, List<Library> libraries, string scripts)
            {
                lib = Path.Combine(scripts, FolderName);
                temp = Path.Combine(scripts, "lib-" + Guid.NewGuid().ToString("N") + ".tmp"); // тот же диск, поэтому установка будет простым переносом
                try
                {
                    foreach (var l in libraries)
                    {
                        foreach (var f in l.Files)
                        {
                            var to = Path.Combine(temp, f.Value);
                            Directory.CreateDirectory(Path.GetDirectoryName(to));
                            source.Copy(f.Key, to);
                            File.SetAttributes(to, FileAttributes.Normal);
                        }
                        var old = l.Files.Where(f => File.Exists(Path.Combine(lib, f.Value))).ToList();
                        if (old.Any(f => !Equal(f.Value))) Different.Add(l);
                        else (old.Count == l.Files.Count ? Same : New).Add(l);
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private bool Equal(string file)
            {
                string a = Path.Combine(temp, file), b = Path.Combine(lib, file);
                return new FileInfo(a).Length == new FileInfo(b).Length && FileCheck.Md5(a) == FileCheck.Md5(b);
            }

            /// <summary>Ставит библиотеки. Прежние отличающиеся файлы уходят в корзину, лишние остаются.</summary>
            public void Install(IEnumerable<Library> libraries, Action<string> recycle)
            {
                foreach (var f in libraries.SelectMany(l => l.Files).ToList())
                {
                    var target = Path.Combine(lib, f.Value);
                    if (File.Exists(target))
                    {
                        if (Equal(f.Value)) continue;
                        recycle(target);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Move(Path.Combine(temp, f.Value), target);
                }
            }

            /// <summary>Чего не хватает самим библиотекам.</summary>
            public List<string> Missing(IEnumerable<Library> libraries, string scripts)
            {
                return libraries.SelectMany(l => l.Files).Select(f => Path.Combine(lib, f.Value))
                    .Where(f => Path.GetExtension(f).Equals(".lua", StringComparison.OrdinalIgnoreCase) && File.Exists(f))
                    .SelectMany(f => Parse(Mods.ReadText(f)).Needed).Distinct().Where(n => !Exists(n, scripts)).ToList();
            }

            public void Dispose() { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
        }
    }
}
