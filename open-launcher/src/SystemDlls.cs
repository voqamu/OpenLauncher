// Защита от подложенных DLL.
//
// Обычно Windows сначала ищет библиотеку рядом с программой и только потом в своей папке. Если рядом с лаунчером,
// например в «Загрузках», окажется чужой файл dwmapi.dll, он загрузился бы вместо системного.
// Здесь лаунчер просит Windows искать библиотеки только в её собственной папке.
// На игру это не действует: она остаётся с обычным поиском, который нужен её плагинам.
using System;
using System.Runtime.InteropServices;

namespace OpenLauncher
{
    public static class SystemDlls
    {
        private const uint SearchSystem32 = 0x800;

        /// <summary>Вызывается первой строкой программы, пока лишнее не успело загрузиться.</summary>
        /// <returns>false, если Windows слишком старая и так не умеет. Лаунчер работает и без этого.</returns>
        public static bool OnlyFromWindows()
        {
            try { return SetDefaultDllDirectories(SearchSystem32); }
            catch (EntryPointNotFoundException) { return false; }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetDefaultDllDirectories(uint flags);
    }
}
