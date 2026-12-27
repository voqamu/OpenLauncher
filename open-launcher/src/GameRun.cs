// Следит, как закончилась игра, запущенная лаунчером. Нужно, чтобы отличить вылет от обычного выхода, см. Crash.cs.
// В саму игру ничего не загружается: Windows сообщает о завершении любой программы и её коде выхода.
//
// Запись о запуске лежит в last-run.json рядом с лаунчером. Если его закрыли раньше игры, он посмотрит,
// чем всё кончилось, при следующем открытии. Ника и адреса сервера в записи нет.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace OpenLauncher
{
    /// <summary>Запущенная игра. Права берутся самые малые: узнать, работает ли она, и код выхода.</summary>
    public sealed class GameProcess : IDisposable
    {
        public int Id { get; private set; }
        /// <summary>Когда запущена, по UTC.</summary>
        public DateTime Started { get; private set; }
        private readonly SafeProcessHandle handle;

        private GameProcess(int id, DateTime started, SafeProcessHandle process)
        {
            Id = id; Started = started; handle = process;
        }

        /// <summary>null, если такой программы уже нет или Windows не разрешает на неё смотреть.</summary>
        public static GameProcess Open(int id)
        {
            var handle = OpenProcess(Synchronize | QueryLimited, false, id);
            long created, exited, kernel, user;
            if (!handle.IsInvalid && GetProcessTimes(handle, out created, out exited, out kernel, out user)) return new GameProcess(id, DateTime.FromFileTimeUtc(created), handle);
            handle.Dispose();
            return null;
        }

        /// <returns>true, если игра закрылась.</returns>
        public bool Wait(int milliseconds) { return WaitForSingleObject(handle, milliseconds) == 0; }

        /// <summary>Код выхода. null, если игра ещё работает.</summary>
        public uint? ExitCode
        {
            get
            {
                uint code;
                return Wait(0) && GetExitCodeProcess(handle, out code) ? code : (uint?)null;
            }
        }

        public void Dispose() { handle.Dispose(); }

        private const uint Synchronize = 0x100000, QueryLimited = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int WaitForSingleObject(SafeProcessHandle process, int milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
    }

    /// <summary>Последний запуск игры.</summary>
    public sealed class GameRun
    {
        public const string FileName = "last-run.json";

        public string Project { get; set; }
        /// <summary>Папка игры в том же виде, что и в настройках, см. Portable.ToSaved.</summary>
        public string Game { get; set; }
        public int ProcessId { get; set; }
        public long StartedTicks { get; set; }
        /// <summary>Запуск без скриптов, см. NoScripts.cs.</summary>
        public bool NoScripts { get; set; }
        /// <summary>В это время работала ещё одна игра. Журналы у них общие, поэтому по ним судить нельзя.</summary>
        public bool Shared { get; set; }

        public DateTime Started { get { return new DateTime(StartedTicks, DateTimeKind.Utc); } }

        /// <param name="process">Игра или null, если следить за ней не удалось.</param>
        public static GameRun Create(Project project, string game, string launcher, GameProcess process, bool noScripts, bool shared)
        {
            return new GameRun
            {
                Project = project.Id, Game = Portable.ToSaved(game, launcher), ProcessId = process == null ? 0 : process.Id,
                StartedTicks = (process == null ? DateTime.UtcNow : process.Started).Ticks, NoScripts = noScripts, Shared = shared
            };
        }

        /// <summary>Без этой записи игра работает как обычно, поэтому ошибка записи не мешает запуску.</summary>
        public void Save(string launcher)
        {
            try { SmallFile.Write(Path.Combine(launcher, FileName), new JavaScriptSerializer().Serialize(this)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>null, если записи нет или она испорчена.</summary>
        public static GameRun Load(string launcher)
        {
            try
            {
                var path = Path.Combine(launcher, FileName);
                var run = File.Exists(path) ? new JavaScriptSerializer().Deserialize<GameRun>(File.ReadAllText(path)) : null;
                return run != null && run.StartedTicks > 0 && run.StartedTicks <= DateTime.UtcNow.Ticks ? run : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Этот запуск разобран. Запись о более новом запуске остаётся.</summary>
        public void Forget(string launcher)
        {
            var last = Load(launcher);
            if (last != null && last.StartedTicks != StartedTicks) return;
            try { File.Delete(Path.Combine(launcher, FileName)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Та же самая игра, если она ещё работает. Номер программы Windows использует повторно, поэтому сверяется и время.</summary>
        public GameProcess Find()
        {
            var process = ProcessId == 0 ? null : GameProcess.Open(ProcessId);
            if (process == null || (process.Started == Started && !process.Wait(0))) return process;
            process.Dispose();
            return null;
        }

        /// <summary>Ждёт, пока игра закроется. Возвращает код выхода или null, если узнать его нельзя.</summary>
        public uint? Wait(GameProcess process)
        {
            if (process != null)
            {
                process.Wait(Timeout.Infinite);
                return process.ExitCode;
            }
            while (ProcessId == 0 && Launch.IsGameRunning()) Thread.Sleep(1000);
            return null;
        }
    }

    public static class SmallFile
    {
        /// <summary>Пишет так, чтобы даже при выключении компьютера файл остался целым: прежний или новый.</summary>
        public static void Write(string path, string text)
        {
            var bytes = new UTF8Encoding(false).GetBytes(text);
            using (var f = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write))
            {
                f.Write(bytes, 0, bytes.Length);
                f.Flush(true);
            }
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null); else File.Move(path + ".tmp", path);
        }
    }
}
