// Старая и новая графика. В официальном списке у некоторых файлов (деревья, оружие) два варианта:
// default и future. Здесь один вариант меняется на другой. Скачанное хранится в папке textures рядом
// с лаунчером, поэтому второй раз качать не нужно.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    /// <summary>Один вариант одного файла игры.</summary>
    public sealed class GraphicsFile
    {
        public string Target;     // куда ставится в папке игры: models\trees.img
        public string UrlPath;    // путь на сервере: models/trees.img_future
        public string StoreName;  // имя в папке textures: trees.img_future
        public string Tag, Hash;
        public long Size;

        public bool Matches(string path)
        {
            var f = new FileInfo(path);
            return f.Exists && f.Length == Size && FileCheck.Md5(path).Equals(Hash, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Официальный список файлов. Последний удачный хранится рядом с лаунчером на случай, если нет интернета.</summary>
    public sealed class FileList
    {
        public string Json;
        public bool Saved; // сервер не ответил, взят сохранённый список

        public static string SavedPath(string folder, Project project)
        {
            return Path.Combine(folder, "files-" + project.Id + ".json");
        }

        public static async Task<FileList> LoadAsync(string url, string savedPath)
        {
            try
            {
                var json = await Net.GetAsync(url).ConfigureAwait(false);
                // Вместо списка может прийти, например, страница входа в чужой Wi-Fi.
                if (!IsList(json)) throw new IOException(L.T("сервер прислал список в неизвестном формате"));
                Save(json, savedPath);
                return new FileList { Json = json };
            }
            catch (Exception)
            {
                var saved = ReadSaved(savedPath);
                if (saved == null) throw;
                return new FileList { Json = saved, Saved = true };
            }
        }

        public static void Save(string json, string path)
        {
            // Без сохранённого списка можно обойтись, поэтому ошибка записи не мешает работе.
            try
            {
                File.WriteAllText(path + ".tmp", json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(path + ".tmp", path, null); else File.Move(path + ".tmp", path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string ReadSaved(string path)
        {
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                return IsList(json) ? json : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static bool IsList(string json)
        {
            try
            {
                var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }
                    .DeserializeObject(json) as Dictionary<string, object>;
                object data;
                return root != null && root.TryGetValue("data", out data) && data is object[] && ((object[])data).Length > 0;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public static class Graphics
    {
        /// <summary>Параметр запуска, который должен совпадать с вариантом файлов.</summary>
        public const string Flag = "-trees_new";
        public const string Old = "default", New = "future";
        public const string StoreFolder = "textures";

        public static List<GraphicsFile> Parse(string manifestJson)
        {
            var root = Json.Parse(manifestJson);
            object data;
            var files = new List<GraphicsFile>();
            if (root != null && root.TryGetValue("data", out data) && data is object[]) Walk((object[])data, "", files);
            return files;
        }

        private static void Walk(object[] items, string folder, List<GraphicsFile> files)
        {
            foreach (var item in items.OfType<Dictionary<string, object>>())
            {
                var name = FileCheck.Text(item, "name");
                if (!FileCheck.IsSafeName(name)) continue;
                object v;
                if (item.TryGetValue("data", out v) && v is object[]) { Walk((object[])v, Path.Combine(folder, name), files); continue; }

                var tag = FileCheck.Text(item, "variant_tag");
                var installAs = FileCheck.Text(item, "install_as");
                var hash = FileCheck.Text(item, "hash");
                if ((tag != Old && tag != New) || !FileCheck.IsSafeName(installAs) || hash == null) continue;
                if (!item.TryGetValue("size", out v) || !(v is int || v is long)) continue;
                files.Add(new GraphicsFile
                {
                    Target = Path.Combine(folder, installAs), StoreName = name, Tag = tag, Hash = hash, Size = Convert.ToInt64(v),
                    UrlPath = string.Join("/", Path.Combine(folder, name).Split('\\').Select(Uri.EscapeDataString))
                });
            }
        }

        /// <summary>Какой вариант стоит в игре. null, если файлы вперемешку или изменены.</summary>
        public static string Installed(List<GraphicsFile> files, string game)
        {
            return new[] { Old, New }.FirstOrDefault(tag => files.Any(f => f.Tag == tag) &&
                files.Where(f => f.Tag == tag).All(f => f.Matches(Path.Combine(game, f.Target))));
        }

        /// <summary>Чего не хватает и в игре, и в папке textures.</summary>
        public static List<GraphicsFile> ToDownload(List<GraphicsFile> files, string tag, string game, string store)
        {
            return files.Where(f => f.Tag == tag && !f.Matches(Path.Combine(game, f.Target)) && !f.Matches(Path.Combine(store, f.StoreName))).ToList();
        }

        /// <summary>Скачивает недостающее в папку textures и сверяет с официальной суммой. Игру не трогает.</summary>
        public static async Task DownloadAsync(List<GraphicsFile> missing, string baseUrl, string store, Action<long> progress)
        {
            Directory.CreateDirectory(store);
            long before = 0;
            foreach (var f in missing)
            {
                var part = Path.Combine(store, f.StoreName + ".part");
                try
                {
                    var done = before;
                    await Net.DownloadAsync(baseUrl + f.UrlPath, part, f.Size, n => progress(done + n)).ConfigureAwait(false);
                    if (!f.Matches(part)) throw new IOException(f.StoreName + L.T(" скачался с ошибкой, контрольная сумма не совпала"));
                    MoveOver(part, Path.Combine(store, f.StoreName));
                }
                finally { File.Delete(part); }
                before += f.Size;
            }
        }

        /// <summary>
        /// Ставит вариант из папки textures. Прежние файлы сначала копируются туда же.
        /// При любой ошибке всё, что успело замениться, возвращается обратно.
        /// </summary>
        public static void Install(List<GraphicsFile> files, string tag, string game, string store)
        {
            var wanted = files.Where(f => f.Tag == tag && !f.Matches(Path.Combine(game, f.Target))).ToList();
            var bad = wanted.FirstOrDefault(f => !f.Matches(Path.Combine(store, f.StoreName)));
            if (bad != null) throw new IOException(L.T("нет файла ") + bad.StoreName);

            var replaced = new List<string>();
            try
            {
                foreach (var f in wanted)
                {
                    var target = Path.Combine(game, f.Target);
                    if (File.Exists(target)) Keep(target, files.Where(x => x.Target == f.Target), store);
                    File.Copy(Path.Combine(store, f.StoreName), target + ".new", true);
                    if (File.Exists(target))
                    {
                        File.Replace(target + ".new", target, target + ".old");
                        replaced.Add(target);
                    }
                    else File.Move(target + ".new", target);
                }
            }
            catch
            {
                foreach (var t in replaced) File.Replace(t + ".old", t, null);
                throw;
            }
            finally
            {
                foreach (var f in wanted) File.Delete(Path.Combine(game, f.Target) + ".new");
            }
            foreach (var t in replaced) File.Delete(t + ".old");
        }

        /// <summary>Сохраняет копию файла, который сейчас будет заменён.</summary>
        private static void Keep(string target, IEnumerable<GraphicsFile> variants, string store)
        {
            var known = variants.FirstOrDefault(v => v.Matches(target));
            // Файл не из официального списка, например мод игрока: у каждой такой копии своё имя.
            var name = known != null ? known.StoreName : Path.GetFileName(target) + "_my_" + FileCheck.Md5(target).Substring(0, 8);
            var copy = Path.Combine(store, name);
            if (known != null ? known.Matches(copy) : File.Exists(copy)) return;
            Directory.CreateDirectory(store);
            try
            {
                File.Copy(target, copy + ".part", true);
                MoveOver(copy + ".part", copy);
            }
            finally { File.Delete(copy + ".part"); }
        }

        private static void MoveOver(string from, string to)
        {
            if (File.Exists(to)) File.Replace(from, to, null); else File.Move(from, to);
        }
    }
}
