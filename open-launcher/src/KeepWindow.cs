// «Не сворачивать игру»: если окно игры свернулось, возвращает его позади остальных окон.
// Свёрнутая игра почти не рисует кадры, поэтому предпросмотр на панели задач застывает.
// Работает снаружи, обычными командами Windows для окон. В саму игру ничего не загружается.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace OpenLauncher
{
    public sealed class KeepWindow
    {
        /// <summary>Столько возвратов подряд за LoopTime значит, что игра упорно сворачивается сама.</summary>
        public const int MaxRestores = 4;
        public static readonly TimeSpan LoopTime = TimeSpan.FromSeconds(10);
        /// <summary>На столько лаунчер отстаёт от такой игры, потом пробует снова.</summary>
        public static readonly TimeSpan PauseTime = TimeSpan.FromSeconds(30);

        /// <summary>Где искать окна игры. Проверки подставляют сюда свои окна, чтобы не трогать настоящую игру.</summary>
        public static Func<List<IntPtr>> FindWindows = GameWindows;
        public static Func<IntPtr> ActiveWindow = GetForegroundWindow;

        private readonly Dictionary<IntPtr, List<DateTime>> restores = new Dictionary<IntPtr, List<DateTime>>();
        private readonly Dictionary<IntPtr, DateTime> pausedUntil = new Dictionary<IntPtr, DateTime>();

        /// <summary>Один проход. Возвращает true, если какое-то окно решено пока не трогать.</summary>
        public bool Check(DateTime now)
        {
            var gaveUp = false;
            foreach (var window in FindWindows())
            {
                if (!IsIconic(window))
                {
                    // Игрок сам вернулся в игру: прошлые сворачивания были обычными переключениями.
                    if (window == ActiveWindow()) { restores.Remove(window); pausedUntil.Remove(window); }
                    continue;
                }
                DateTime until;
                if (pausedUntil.TryGetValue(window, out until) && now < until) continue;
                List<DateTime> times;
                if (!restores.TryGetValue(window, out times)) restores[window] = times = new List<DateTime>();
                times.RemoveAll(t => now - t > LoopTime);
                if (times.Count >= MaxRestores)
                {
                    pausedUntil[window] = now + PauseTime; // иначе окно мигало бы без конца
                    times.Clear();
                    gaveUp = true;
                    continue;
                }
                times.Add(now);
                Restore(window);
            }
            return gaveUp;
        }

        /// <summary>Начать заново: переключатель выключили и включили снова.</summary>
        public void Forget()
        {
            restores.Clear();
            pausedUntil.Clear();
        }

        private static List<IntPtr> GameWindows()
        {
            var found = new List<IntPtr>();
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Launch.GameExe)))
            {
                using (p)
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero) found.Add(p.MainWindowHandle); }
                    catch (InvalidOperationException) { } // игра закрылась во время проверки
                }
            }
            return found;
        }

        private static void Restore(IntPtr window)
        {
            // Обе команды не ждут ответа игры, поэтому лаунчер не зависнет вместе с ней.
            ShowWindowAsync(window, ShowNoActivate);
            SetWindowPos(window, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate | Async);
        }

        private const int ShowNoActivate = 4;
        private static readonly IntPtr Bottom = new IntPtr(1);
        private const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10, Async = 0x4000;

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
