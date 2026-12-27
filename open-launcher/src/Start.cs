// Запуск игры. Один и тот же код работает для кнопки «Играть» и для ярлыка на рабочем столе.
//
// Ярлык запускает OpenLauncher.exe с параметрами «--play проект адрес порт ник». Окно при этом не открывается.
// Всё остальное (память, переключатели, DLL) берётся из settings.json в момент запуска.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace OpenLauncher
{
    /// <summary>Подготовленный запуск: проверки пройдены, вопросы заданы.</summary>
    public sealed class GameStart
    {
        public string Game, Arguments;
        public Project Project;
        public List<string> Dlls;
        public Dictionary<string, string> Variables;

        /// <summary>Папка игры на этом компьютере или null.</summary>
        public static string FindFolder(Project project, Settings settings, string launcher)
        {
            string saved;
            settings.GameFolders.TryGetValue(project.Id, out saved);
            return FindFolder(project, saved, launcher);
        }

        /// <param name="saved">Папка, выбранная игроком, как она записана в настройках, или null.</param>
        public static string FindFolder(Project project, string saved, string launcher)
        {
            return Portable.FromSaved(saved, launcher) ?? Launch.FindGame(project, launcher);
        }

        /// <param name="registered">Как «Документы» записаны в реестре.</param>
        /// <param name="documents">Обычные «Документы».</param>
        /// <param name="ask">Вопрос «да или нет».</param>
        /// <returns>null, если игрок отказался.</returns>
        public static GameStart Prepare(Project project, Server server, Settings settings, string game, string launcher, string registered, string documents, Func<string, bool> ask)
        {
            if (Swap.IsPending(launcher)) throw new InvalidOperationException(L.T("переключение сборки не закончено. Откройте лаунчер, он доведёт его до конца"));
            var start = new GameStart
            {
                Game = game, Project = project,
                Arguments = Launch.BuildArguments(project, server, settings),
                Dlls = settings.PreloadDlls ? Preload.Find(game) : new List<string>()
            };
            if (ModernCore.Installed(game).Count > 0) ModernCore.TurnOffReports(game); // настройку могли сбросить
            if (!Portable.IsBeside(game, launcher)) return start;

            var problem = Portable.WhyNot(launcher, registered);
            if (problem == null)
            {
                Portable.Prepare(project, launcher, registered, documents);
                start.Variables = Portable.Variables(launcher);
                return start;
            }
            return ask(L.T("Запустить игру без папки ") + Portable.ProfileFolder + L.T("?\n\nПричина: ") + problem +
                L.T(". Настройки, чат-логи и скриншоты игра запишет в «Документы» этого компьютера.")) ? start : null;
        }

        /// <summary>Запись об этом запуске, по ней потом разбирается вылет.</summary>
        public GameRun Record { get; private set; }

        /// <summary>Почему не удалось поменять гильзу, см. OldCasing.cs. Обычно null.</summary>
        public string CasingProblem { get; private set; }

        /// <param name="noScripts">Один раз без MoonLoader, см. NoScripts.cs. Вернуть его должен тот, кто запускал: NoScripts.WaitAndRestore.</param>
        /// <returns>Запущенная игра или null, если следить за ней не удалось.</returns>
        public GameProcess Run(string launcher, bool noScripts = false)
        {
            var shared = Launch.IsGameRunning();
            if (noScripts) NoScripts.TurnOff(Game, launcher);
            else
            {
                NoScripts.Restore(launcher); // прошлый запуск без скриптов мог прерваться
                NoScripts.RestoreLeft(Game);
            }
            CasingProblem = OldCasing.Update(Project, Game, launcher);
            GameProcess process;
            try { process = Dlls.Count == 0 ? Launch.Start(Game, Arguments, Variables) : Preload.Start(Game, Arguments, Dlls, Variables); }
            catch
            {
                if (noScripts) NoScripts.Restore(launcher);
                throw;
            }
            Record = GameRun.Create(Project, Game, launcher, process, noScripts, shared);
            Record.Save(launcher);
            return process;
        }
    }

    /// <summary>Запуск с ярлыка, без окна лаунчера.</summary>
    public static class QuickStart
    {
        public const string Flag = "--play";

        /// <summary>Параметры для ярлыка. Все значения проверены, поэтому кавычки не нужны.</summary>
        public static string Arguments(Project project, Server server, string nick)
        {
            if (!Launch.IsValidNick(nick) || !ServerList.IsValidHost(server.Host)) throw new ArgumentException(L.T("недопустимый ник или адрес сервера"));
            return string.Join(" ", Flag, project.Id, server.Host, server.Port, nick);
        }

        /// <summary>Разбирает параметры ярлыка. false, если они испорчены.</summary>
        public static bool TryParse(string[] args, out Project project, out Server server, out string nick)
        {
            project = null; server = null; nick = null;
            int port;
            if (args.Length != 5 || args[0] != Flag || !int.TryParse(args[3], out port) || port < 1 || port > 65535) return false;
            if (!ServerList.IsValidHost(args[2]) || !Launch.IsValidNick(args[4])) return false;
            project = Project.All.FirstOrDefault(p => p.Id == args[1]);
            server = new Server { Host = args[2], Port = port, Name = args[2] };
            nick = args[4];
            return project != null;
        }

        /// <summary>
        /// Запускает игру. Настройки только читает, поэтому открытому лаунчеру не мешает.
        /// С «Не сворачивать игру» остаётся работать без окна, пока игра не закроется.
        /// </summary>
        /// <param name="error">Показывает сообщение об ошибке.</param>
        /// <returns>true, если игра запущена.</returns>
        public static bool Play(string[] args, string launcher, string registered, string documents, Func<string, bool> ask, Action<string> error)
        {
            Settings settings;
            try
            {
                Project project; Server server; string nick;
                if (!TryParse(args, out project, out server, out nick)) throw new InvalidOperationException(L.T("ярлык испорчен, создайте его заново в лаунчере"));
                settings = Settings.Load(Path.Combine(launcher, "settings.json"));
                settings.Nick = nick;
                var game = GameStart.FindFolder(project, settings, launcher);
                if (game == null) throw new InvalidOperationException(L.T("не найдена папка с игрой. Откройте лаунчер и укажите её"));
                using (var files = FilesLock.TryTake(launcher))
                {
                    if (files == null) throw new InvalidOperationException(L.T("лаунчер сейчас меняет файлы игры. Дождитесь, пока он закончит"));
                    if (Swap.IsPending(launcher) && !Launch.IsGameRunning())
                    {
                        Swap.Recover(launcher);
                        game = GameStart.FindFolder(project, settings, launcher) ?? game;
                    }
                    if (Launch.IsGameRunning() && !ask(L.T("Игра уже запущена. Запустить ещё одну копию?"))) return false;
                    var start = GameStart.Prepare(project, server, settings, game, launcher, registered, documents, ask);
                    if (start == null) return false;
                    using (start.Run(launcher)) { } // чем кончилась игра, лаунчер разберёт, когда его откроют
                }
            }
            catch (Exception e)
            {
                error(L.T("Не удалось запустить игру: ") + (PcCheck.StartProblem(e) ?? e.GetBaseException().Message.TrimEnd('.')) + ".");
                return false;
            }

            if (settings.KeepWindow)
            {
                var keep = new KeepWindow();
                do
                {
                    Thread.Sleep(1000);
                    keep.Check(DateTime.UtcNow);
                }
                while (Launch.IsGameRunning());
            }
            return true;
        }
    }

    /// <summary>
    /// Не даёт запустить игру с ярлыка, пока окно лаунчера меняет её файлы. Это обычный занятый файл:
    /// Windows освобождает и удаляет его сама, даже если лаунчер завершился с ошибкой.
    /// </summary>
    public static class FilesLock
    {
        /// <summary>null, если файлы игры уже кто-то меняет.</summary>
        public static IDisposable TryTake(string launcher)
        {
            try
            {
                return new FileStream(Path.Combine(launcher, "files.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
