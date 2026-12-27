// «Запустить без скриптов»: одна игра без MoonLoader, чтобы проверить, в скриптах ли дело.
//   1. В no-scripts.json записывается, в какой игре он выключен.
//   2. MoonLoader.asi получает другое имя, и игра его не видит. Скрипты и их настройки не затрагиваются.
//   3. Плагины игра загружает в самом начале, поэтому примерно через минуту после запуска имя возвращается.
// Если лаунчер или компьютер в эту минуту выключились, имя вернётся при следующем открытии лаунчера
// или запуске с ярлыка. Даже без записи файл находится по имени.
using System;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace OpenLauncher
{
    public static class NoScripts
    {
        public const string FileName = "no-scripts.json", Hidden = ".off-once";

        /// <summary>За это время игра точно начала загружать плагины. Проверки ставят меньше.</summary>
        public static TimeSpan ShortWait = TimeSpan.FromSeconds(60);
        /// <summary>Столько ждём самое большее, если окно игры так и не появилось.</summary>
        public static TimeSpan LongWait = TimeSpan.FromMinutes(5);
        /// <summary>Есть ли у игры окно: значит, плагины уже загружены.</summary>
        public static Func<bool> HasWindow = () => KeepWindow.FindWindows().Count > 0;

        public sealed class Record
        {
            public string Game { get; set; }
            public long SinceTicks { get; set; }
        }

        /// <summary>MoonLoader сейчас выключен на один запуск.</summary>
        public static bool IsPending(string launcher) { return File.Exists(Path.Combine(launcher, FileName)); }

        public static void TurnOff(string game, string launcher)
        {
            if (!Restore(launcher)) throw new IOException(L.T("не удалось вернуть MoonLoader после прошлого запуска без скриптов"));
            RestoreLeft(game);
            if (!MoonLoader.IsInstalled(game)) throw new IOException(L.T("в игре нет MoonLoader, она и так запускается без скриптов"));
            var journal = Path.Combine(launcher, FileName);
            SmallFile.Write(journal, new JavaScriptSerializer().Serialize(new Record { Game = Portable.ToSaved(game, launcher), SinceTicks = DateTime.UtcNow.Ticks }));
            try { File.Move(Asi(game), Asi(game) + Hidden); }
            catch
            {
                File.Delete(journal);
                throw;
            }
        }

        /// <summary>Возвращает MoonLoader сразу.</summary>
        /// <returns>false, если пока не вышло, например диск с игрой отключён. Запись остаётся, и лаунчер попробует ещё раз.</returns>
        public static bool Restore(string launcher)
        {
            var journal = Path.Combine(launcher, FileName);
            if (!File.Exists(journal)) return true;
            try
            {
                var record = Read(journal);
                if (record != null)
                {
                    var game = Portable.FromSaved(record.Game, launcher);
                    if (game == null) return false;
                    PutBack(game);
                }
                File.Delete(journal);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>Запись пропала, а файл остался выключенным: например, папку лаунчера удалили и скачали заново.</summary>
        public static void RestoreLeft(string game)
        {
            if (game == null || !File.Exists(Asi(game) + Hidden)) return;
            try { PutBack(game); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Ждёт, пока игра загрузит плагины или закроется, и возвращает MoonLoader.</summary>
        /// <param name="process">Игра, если её запустил этот лаунчер, иначе null.</param>
        public static bool WaitAndRestore(string launcher, GameProcess process)
        {
            var journal = Path.Combine(launcher, FileName);
            for (var tries = 0; tries < 60; )
            {
                if (!File.Exists(journal)) return true;
                if (IsTime(journal, process))
                {
                    if (Restore(launcher)) return true;
                    tries++;
                }
                Thread.Sleep(500);
            }
            return false;
        }

        private static bool IsTime(string journal, GameProcess process)
        {
            var record = Read(journal);
            if (record == null) return true;
            var passed = DateTime.UtcNow - new DateTime(record.SinceTicks, DateTimeKind.Utc);
            if (passed < TimeSpan.Zero || passed >= LongWait) return true; // часы могли перевести
            if (process != null ? process.Wait(0) : !Launch.IsGameRunning() && passed.TotalSeconds >= ShortWait.TotalSeconds / 4) return true;
            return passed >= ShortWait && HasWindow();
        }

        private static Record Read(string journal)
        {
            try
            {
                var record = new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(journal));
                return record != null && record.SinceTicks > 0 && record.SinceTicks < DateTime.MaxValue.Ticks ? record : null;
            }
            catch (ArgumentException) { return null; } // испорчена: файл найдётся по имени, см. RestoreLeft
            catch (InvalidOperationException) { return null; }
        }

        private static void PutBack(string game)
        {
            string asi = Asi(game), hidden = asi + Hidden;
            if (!File.Exists(hidden)) return;
            if (!File.Exists(asi)) { File.Move(hidden, asi); return; }
            // Пока MoonLoader был выключен, его поставили заново. Рабочим остаётся новый, а отличающийся прежний не пропадёт.
            if (ModernCore.Sha256(hidden) == ModernCore.Sha256(asi)) File.Delete(hidden);
            else if (!File.Exists(asi + Mods.Disabled)) File.Move(hidden, asi + Mods.Disabled);
        }

        private static string Asi(string game) { return Path.Combine(game, MoonLoader.AsiName); }
    }
}
