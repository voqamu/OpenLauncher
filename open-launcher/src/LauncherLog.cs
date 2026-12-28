// Журнал сбоев самого лаунчера: launcher-crash.log рядом с программой. Появляется, только если лаунчер закрылся из-за ошибки.
// Пути, ники и имя пользователя в него не попадают. Никуда не отправляется.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenLauncher
{
    public static class LauncherLog
    {
        public const string FileName = "launcher-crash.log";
        private const int MaxSize = 200000, MaxShown = 2000;

        /// <returns>true, если записать удалось.</returns>
        public static bool Write(string launcher, Version version, Exception error, DateTime now)
        {
            try
            {
                var path = Path.Combine(launcher, FileName);
                var settings = Settings.Load(Path.Combine(launcher, "settings.json"));
                var text = now.ToString("yyyy-MM-dd HH:mm:ss") + "  Open Launcher " + version + ", Windows " + Environment.OSVersion.Version.ToString(3) + "\r\n" +
                    Privacy.Clean(error + "", settings.Nicks.Concat(new[] { settings.Nick })) + "\r\n\r\n";
                if (File.Exists(path) && new FileInfo(path).Length > MaxSize) File.Delete(path);
                File.AppendAllText(path, text, new UTF8Encoding(false));
                return true;
            }
            catch (Exception) { return false; } // лаунчер и так закрывается, вторая ошибка скрыла бы первую
        }

        /// <summary>Последняя запись журнала или пусто. Нужна для «Сообщить об ошибке».</summary>
        public static string Last(string launcher)
        {
            try
            {
                var path = Path.Combine(launcher, FileName);
                if (!File.Exists(path)) return "";
                var text = File.ReadAllText(path, Encoding.UTF8);
                var starts = Regex.Matches(text, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  Open Launcher ", RegexOptions.Multiline);
                if (starts.Count > 0) text = text.Substring(starts[starts.Count - 1].Index);
                text = text.Trim();
                return text.Length > MaxShown ? text.Substring(0, MaxShown) + "..." : text;
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        /// <summary>
        /// Завершает лаунчер сразу, когда всё уже сохранено. При обычном завершении Windows ещё вызывает каждую загруженную библиотеку,
        /// и драйвер видеокарты AMD изредка падал на этом шаге: окно уже закрыто, а Windows записывает сбой лаунчера.
        /// </summary>
        public static void Exit() { TerminateProcess(GetCurrentProcess(), 0); }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(IntPtr process, uint code);
    }
}
