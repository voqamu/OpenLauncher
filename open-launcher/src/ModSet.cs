// Набор MoonLoader с сервера проекта: тот же, что ставит официальный лаунчер в своём разделе «Моды».
// В нём сам MoonLoader, около сотни библиотек (mimgui, samp.events, fAwesome6 и другие) и три служебных скрипта авторов MoonLoader.
// samp.events в нём исправлен под диалоги Arizona, в обычном SAMP.Lua этого нет.
//
// Список с размерами и контрольными суммами приходит с сервера проекта, как и список файлов игры. Формат у них один.
// Файлы, которые уже лежат в игре, не заменяются.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace OpenLauncher
{
    public static class ModSet
    {
        private const string AsiName = "MoonLoader.asi", LuaName = "lua51.dll";
        private static readonly string Scripts = Mods.FolderName + "\\", Lib = Scripts + Libraries.FolderName + "\\";

        public static async Task<List<GameFile>> ListAsync(Project project)
        {
            return Parse(await Net.GetAsync(project.ModListUrl).ConfigureAwait(false));
        }

        /// <summary>Берёт из списка только MoonLoader и его папку: другие файлы игры этот список менять не должен.</summary>
        public static List<GameFile> Parse(string json)
        {
            var files = GameUpdate.Parse(json, "").Where(f => Is(f.Target, AsiName) || Is(f.Target, LuaName) || Starts(f.Target, Scripts)).ToList();
            if (!files.Any(f => Is(f.Target, AsiName))) throw new FormatException(L.T("в списке модов нет ") + AsiName);
            return files;
        }

        /// <summary>Чего из набора нет в игре. Выключенные игроком скрипты не возвращаются.</summary>
        public static List<GameFile> Missing(List<GameFile> files, string game)
        {
            return files.Where(f => !File.Exists(Path.Combine(game, f.Target)) && !File.Exists(Path.Combine(game, f.Target) + Mods.Disabled)).ToList();
        }

        /// <summary>
        /// Только библиотеки и то, что им нужно. Своя библиотека игрока другой версии остаётся как есть:
        /// недостающими файлами дополняются лишь те, которые не работают.
        /// </summary>
        /// <param name="wanted">Имена, которых не хватает скриптам.</param>
        public static List<GameFile> MissingLibraries(List<GameFile> files, string game, IEnumerable<string> wanted)
        {
            var broken = new HashSet<string>(wanted.Select(n => LibrarySetup.Plain(n).Split('.')[0]), StringComparer.OrdinalIgnoreCase);
            return Missing(files, game).Where(f =>
            {
                if (!Starts(f.Target, Lib)) return Starts(f.Target, Scripts + "resource\\");
                var first = f.Target.Substring(Lib.Length).Split('\\')[0];
                var path = Path.Combine(game, Lib + first);
                return broken.Contains(first) || broken.Contains(Path.GetFileNameWithoutExtension(first)) || !Directory.Exists(path);
            }).ToList();
        }

        /// <summary>Скачивает и ставит файлы. Сам MoonLoader ставится последним: без него остальные ни на что не влияют.</summary>
        /// <param name="store">Папка рядом с лаунчером. Недокачанное остаётся там и в следующий раз продолжается.</param>
        /// <param name="progress">Сколько скачано, например «12 из 30 МБ». Вызывается не из потока окна.</param>
        public static async Task InstallAsync(Project project, List<GameFile> missing, string game, string store, Action<string> progress)
        {
            await DownloadAsync(project, missing, store, progress).ConfigureAwait(false);
            Place(project, missing, game, store);
        }

        private static string Stage(Project project, string store) { return Path.Combine(store, project.Id); }

        private static async Task DownloadAsync(Project project, List<GameFile> missing, string store, Action<string> progress)
        {
            var stage = Stage(project, store);
            var left = missing.GroupBy(f => f.Hash.ToLowerInvariant()).Select(g => g.First()).Where(f => !GameUpdate.IsStaged(stage, f)).ToList();
            if (left.Count == 0) return;
            var text = new DownloadText(left.Sum(f => f.Size));
            await GameUpdate.DownloadAsync(left, project.ModFilesUrl, stage, n =>
            {
                var state = text.Next(n);
                if (state != null) progress(state);
            }).ConfigureAwait(false);
        }

        private static void Place(Project project, List<GameFile> missing, string game, string store)
        {
            if (missing.Count == 0) return;
            var plan = new UpdatePlan();
            plan.Download.AddRange(missing.OrderBy(f => Is(f.Target, AsiName)));
            GameUpdate.Install(plan, game, Stage(project, store), Path.Combine(store, "replaced"), new Dictionary<string, string>());
        }

        /// <summary>Ставит MoonLoader: набор с сервера проекта, а если сервер не отвечает, архив с сайта авторов.</summary>
        /// <returns>Пояснение, если пришлось брать архив, иначе пустая строка.</returns>
        public static async Task<string> SetUpMoonLoaderAsync(Project project, string game, string store, PluginRelease spare, Action<string> progress)
        {
            List<GameFile> missing = null;
            var ready = false;
            try
            {
                missing = Missing(await ListAsync(project).ConfigureAwait(false), game);
                await DownloadAsync(project, missing, store, progress).ConfigureAwait(false);
                ready = true;
            }
            catch (Exception e)
            {
                if (!IsServerProblem(e)) throw;
            }
            if (ready)
            {
                Place(project, missing, game, store);
                return "";
            }
            await MoonLoader.DownloadAsync(spare, store).ConfigureAwait(false);
            MoonLoader.Install(spare, game, store);
            return L.T(" Не получилось скачать набор с сервера ") + project.Title + L.T(", поэтому взят архив с blast.hk без дополнительных библиотек.");
        }

        private static bool IsServerProblem(Exception e)
        {
            var code = e.HResult & 0xFFFF;
            if (code == 39 || code == 112) return false; // кончилось место: другой источник не поможет
            return e is System.Net.Http.HttpRequestException || e is TaskCanceledException || e is IOException || e is FormatException;
        }

        private static bool Is(string a, string b) { return a.Equals(b, StringComparison.OrdinalIgnoreCase); }

        private static bool Starts(string path, string folder) { return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase); }
    }
}
