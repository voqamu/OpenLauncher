// Известные библиотеки скриптов: лаунчер ставит их по кнопке.
//
// Почти все лежат в наборе с сервера проекта, см. ModSet.cs. Чего в нём нет, берётся у автора: адрес, размер и контрольная сумма
// записаны ниже намеренно, другой файл лаунчер не поставит. По одному имени легко получить чужой файл, поэтому поиска в интернете нет.
// После правки списка запустите test.cmd --live.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace OpenLauncher
{
    public sealed class LibraryRelease
    {
        /// <summary>Название, версия и страница авторов, чтобы игрок видел, что и откуда скачивается.</summary>
        private string title;
        public string Title { get { return L.T(title); } set { title = value; } }
        public string Version, Site;
        /// <summary>Имена для require(...), которые эта библиотека даёт. Другие имена она не обещает.</summary>
        public string[] Names;
        /// <summary>Что нужно ей самой.</summary>
        public string[] Needs = new string[0];
        /// <summary>
        /// FileName здесь имя, под которым файл сохраняется. Если файлов несколько, они лежат в одной папке.
        /// null: библиотеки из набора с сервера проекта.
        /// </summary>
        public PluginRelease[] Files;

        /// <summary>Набор с сервера проекта. Имена здесь только для того, чтобы знать заранее, поможет ли кнопка.</summary>
        public static readonly LibraryRelease Set = new LibraryRelease
        {
            Title = /*ru*/"набор библиотек",
            Names = ("ADDONS LIP MoonAdditions MoonBot MoonImGui MoonMonet RakLua SAMemory SFlua aeslua asyncoperations base64 basexx bass bitex cjson class " +
                "colorise copas crc32ffi des56 dkjson effil encoding events fAwesome5 fAwesome6 fAwesome6_solid faIcons hooks htmlparser iconv imgui " +
                "imgui_addons imgui_notf imgui_piemenu imgui_piemenu_mod imspinner inspect json2lua jsoncfg lanes lcurl lfs lockbox log ltn12 lua2json luairc " +
                "matrix3x3 md5 mgtweaks mime mimgui mimgui_hotkeys mimhotkey mimtoasts moonloader neatjson path raknet render requests rkeys sampfuncs set " +
                "sha1 snet socket ssl synchronization tabcfg tabler_icons utf8 utf8data util vector3d vkeys windows xml " +
                "SAMemory.shared SFlua.addition SFlua.bitstream SFlua.cdef SFlua.const copas.ftp copas.http copas.limit copas.lock copas.queue copas.semaphore " +
                "copas.smtp copas.timer game.globals game.keys game.models game.weapons imcustom.hotkey imcustom.piemenu mimgui.cdefs mimgui.dx9 mimgui.imgui " +
                "samp.events samp.raknet samp.synchronization samp.events.bitstream_io samp.events.core samp.events.extra_types samp.events.handlers " +
                "samp.events.utils socket.ftp socket.headers socket.http socket.smtp socket.tp socket.url ssl.https windows.message").Split(' ')
        };

        public static readonly LibraryRelease[] All =
        {
            Set,
            new LibraryRelease
            {
                // Выпусков у автора нет, поэтому записано состояние от 23.10.2026.
                Title = "arizona-events", Version = "1c63530", Site = "github.com/wojciech941/arizona-events",
                Names = new[] { "arizona-events", "arizona-events.core", "arizona-events.bitstream", "arizona-events.subprocess" },
                Needs = new[] { "vector3d" },
                Files = new[] { new PluginRelease
                {
                    Url = "https://codeload.github.com/wojciech941/arizona-events/zip/1c635304c79bd7e5ceeb021bbf0539001faffd7a", FileName = Archive,
                    Size = 10036, Sha256 = "78f22381337eff7da18f0fb5c3eae7a0e82d17a2c5153f27fa79a1b86ab991a6"
                } }
            },
        };

        private const string Archive = "archive.zip";
    }

    public static class LibrarySetup
    {
        /// <summary>«lib/samp/events» и «lib.samp.events» это то же, что «samp.events».</summary>
        public static string Plain(string name)
        {
            var plain = name.Replace('/', '.').Replace('\\', '.');
            return plain.StartsWith(Libraries.FolderName + ".", StringComparison.OrdinalIgnoreCase) ? plain.Substring(Libraries.FolderName.Length + 1) : plain;
        }

        /// <summary>Кто даёт библиотеку с таким именем. null, если лаунчер её не знает.</summary>
        public static LibraryRelease Find(string name)
        {
            var plain = Plain(name);
            return LibraryRelease.All.FirstOrDefault(r => r.Names.Contains(plain, StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>Что скачать, чтобы появились эти библиотеки и всё, что нужно им самим.</summary>
        /// <param name="scripts">Папка moonloader.</param>
        public static List<LibraryRelease> Plan(IEnumerable<string> missing, string scripts)
        {
            var plan = new List<LibraryRelease>();
            var queue = new Queue<string>(missing);
            while (queue.Count > 0)
            {
                var release = Find(queue.Dequeue());
                if (release == null || plan.Contains(release)) continue;
                plan.Add(release);
                foreach (var n in release.Needs.Where(n => !Libraries.Exists(n, scripts))) queue.Enqueue(n);
            }
            return plan;
        }

        /// <summary>Скачивает и сверяет с контрольной суммой.</summary>
        /// <param name="folder">Пустая временная папка.</param>
        /// <returns>Путь для Libraries.Source.Open.</returns>
        public static async Task<string> DownloadAsync(LibraryRelease release, string folder)
        {
            foreach (var f in release.Files)
            {
                var path = Path.Combine(folder, f.FileName);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                await Net.DownloadAsync(f.Url, path, f.Size, n => { }).ConfigureAwait(false);
                if (!ModernCore.Sha256(path).Equals(f.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("файл не совпал с контрольной суммой"));
            }
            var first = Path.Combine(folder, release.Files[0].FileName);
            return release.Files.Length == 1 ? first : Path.GetDirectoryName(first);
        }

        /// <summary>Ставит скачанное. Библиотеки, которые уже есть и работают, не трогает.</summary>
        /// <param name="replace">Спрашивает, можно ли заменить библиотеку, от которой осталась только часть с другими файлами.</param>
        /// <returns>false, если игрок отказался от замены.</returns>
        public static bool Install(LibraryRelease release, string downloaded, string scripts, Func<string, bool> replace, Action<string> recycle)
        {
            var broken = new HashSet<string>(release.Names.Where(n => !Libraries.Exists(n, scripts)).Select(n => n.Split('.')[0]), StringComparer.OrdinalIgnoreCase);
            using (var source = Libraries.Source.Open(downloaded))
            {
                var found = Libraries.Find(source, release.Names);
                if (found.Count == 0) throw new IOException(L.T("в архиве нет библиотеки"));
                using (var ready = new Libraries.Prepared(source, found, scripts))
                {
                    var different = ready.Different.Where(l => broken.Contains(l.Name)).ToList();
                    if (different.Count > 0 && !replace(string.Join(", ", different.Select(l => l.Name)))) return false;
                    ready.Install(ready.New.Concat(different), recycle);
                    return true;
                }
            }
        }
    }
}
