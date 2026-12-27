// НЕБЕЗОПАСНАЯ ФУНКЦИЯ, по умолчанию выключена.
//
// Загружает в игру DLL, которые игрок сам положил в папку preloading_plugins, до начала её работы:
//   1. игра запускается приостановленной;
//   2. в её память записывается путь к DLL;
//   3. в игре вызывается обычная системная функция LoadLibraryW с этим путём;
//   4. игра продолжает работу.
// Такая DLL получает все права игры, поэтому загружать стоит только то, чему вы доверяете.
// Ничего не скрывается: DLL видны в списке модулей игры, как и любые другие.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenLauncher
{
    public static class Preload
    {
        public const string FolderName = "preloading_plugins";
        private const int TimeoutMs = 15000;

        /// <summary>DLL из папки preloading_plugins по алфавиту. Вложенные папки не просматриваются.</summary>
        public static List<string> Find(string gameFolder)
        {
            var folder = Path.Combine(gameFolder, FolderName);
            if (!Directory.Exists(folder)) return new List<string>();
            return Directory.GetFiles(folder)
                .Where(f => Path.GetExtension(f).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Игра 32-битная, поэтому и DLL должны быть 32-битными.</summary>
        public static bool Is32BitDll(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new BinaryReader(f))
            {
                if (f.Length < 0x40 || r.ReadUInt16() != 0x5A4D) return false; // MZ
                f.Position = 0x3C;
                var pe = r.ReadUInt32();
                if (pe > f.Length - 24) return false;
                f.Position = pe;
                if (r.ReadUInt32() != 0x4550 || r.ReadUInt16() != 0x14C) return false; // PE, x86
                f.Position = pe + 22;
                return (r.ReadUInt16() & 0x2000) != 0; // это именно DLL
            }
        }

        /// <summary>
        /// Запускает игру с указанными DLL. Если хотя бы одна не загрузилась,
        /// запущенная копия закрывается: игра с половиной модов хуже понятной ошибки.
        /// </summary>
        /// <returns>Запущенная игра или null, если следить за ней не удалось.</returns>
        public static GameProcess Start(string gameFolder, string arguments, IList<string> dlls, IDictionary<string, string> environment = null)
        {
            if (IntPtr.Size != 4) throw new InvalidOperationException(L.T("лаунчер должен быть собран 32-битным (см. build.cmd)"));
            var wrong = dlls.FirstOrDefault(d => !Is32BitDll(d));
            if (wrong != null) throw new InvalidOperationException(Path.GetFileName(wrong) + L.T(" не 32-битная DLL. Уберите её из ") + FolderName);

            var exe = Path.Combine(gameFolder, Launch.GameExe);
            var startup = new StartupInfo();
            startup.Size = Marshal.SizeOf(startup);
            ProcessInfo game;
            var variables = Marshal.StringToHGlobalUni(EnvironmentBlock(environment));
            bool started;
            int error;
            try
            {
                started = CreateProcessW(exe, new StringBuilder("\"" + exe + "\" " + arguments), IntPtr.Zero, IntPtr.Zero, false,
                    CreateSuspended | UnicodeEnvironment, variables, gameFolder, ref startup, out game);
                error = Marshal.GetLastWin32Error();
            }
            finally { Marshal.FreeHGlobal(variables); }
            if (!started)
            {
                if (error == 740) throw new InvalidOperationException(L.T("игра требует прав администратора, с ними загрузка DLL не работает. Выключите её или снимите права в свойствах ") + Launch.GameExe);
                throw new Win32Exception(error);
            }
            try
            {
                foreach (var dll in dlls) Load(game.Process, dll);
                if (ResumeThread(game.Thread) == uint.MaxValue) throw new Win32Exception();
                return GameProcess.Open(game.ProcessId);
            }
            catch
            {
                TerminateProcess(game.Process, 1); // только что запущенная нами копия, играть в ней ещё не начали
                throw;
            }
            finally
            {
                CloseHandle(game.Thread);
                CloseHandle(game.Process);
            }
        }

        /// <summary>Переменные лаунчера с заменами в виде, который ждёт Windows: «имя=значение», через нулевой символ, по алфавиту.</summary>
        private static string EnvironmentBlock(IDictionary<string, string> changes)
        {
            var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables()) all[(string)v.Key] = (string)v.Value;
            if (changes != null) foreach (var v in changes) all[v.Key] = v.Value;
            return string.Concat(all.Select(v => v.Key + "=" + v.Value + "\0")) + "\0";
        }

        private static void Load(IntPtr process, string dll)
        {
            var path = Encoding.Unicode.GetBytes(Path.GetFullPath(dll) + "\0");
            var size = new UIntPtr((uint)path.Length);
            var memory = VirtualAllocEx(process, IntPtr.Zero, size, CommitAndReserve, ReadWrite);
            if (memory == IntPtr.Zero) throw new Win32Exception();
            UIntPtr written;
            if (!WriteProcessMemory(process, memory, path, size, out written)) throw new Win32Exception();

            var loadLibrary = GetProcAddress(GetModuleHandleW("kernel32.dll"), "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero) throw new Win32Exception();
            uint id;
            var thread = CreateRemoteThread(process, IntPtr.Zero, UIntPtr.Zero, loadLibrary, memory, 0, out id);
            if (thread == IntPtr.Zero) throw new Win32Exception();
            try
            {
                if (WaitForSingleObject(thread, TimeoutMs) != 0) throw new InvalidOperationException(Path.GetFileName(dll) + L.T(" не загрузилась за ") + TimeoutMs / 1000 + L.T(" секунд"));
                uint module;
                if (!GetExitCodeThread(thread, out module)) throw new Win32Exception();
                if (module == 0) throw new InvalidOperationException(Path.GetFileName(dll) + L.T(" не загрузилась. Возможно, файл повреждён или ему не хватает других DLL"));
            }
            finally { CloseHandle(thread); }
            VirtualFreeEx(process, memory, UIntPtr.Zero, Release);
        }

        private const uint CreateSuspended = 0x4, UnicodeEnvironment = 0x400, CommitAndReserve = 0x3000, ReadWrite = 0x4, Release = 0x8000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartupInfo
        {
            public int Size;
            public string Reserved, Desktop, Title;
            public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
            public short ShowWindow, Reserved2Size;
            public IntPtr Reserved2, StdInput, StdOutput, StdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            public IntPtr Process, Thread;
            public int ProcessId, ThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processSecurity, IntPtr threadSecurity,
            bool inheritHandles, uint flags, IntPtr environment, string currentFolder, ref StartupInfo startup, out ProcessInfo info);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint type);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] data, UIntPtr size, out UIntPtr written);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr security, UIntPtr stack, IntPtr start, IntPtr parameter, uint flags, out uint id);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeThread(IntPtr thread, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
