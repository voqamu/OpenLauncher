// Старые частицы: кровь, искры и дым, какими они были до Arizona Future.
//
// Это настройка самой игры, в её меню она называется «Эффекты частиц»: «Классические» или «Улучшенные».
// Игра хранит выбор в реестре, читает его при запуске и меняет, только когда его меняет игрок.
// Лаунчер своего состояния не держит: показывает то, что записано, и пишет, только когда нажали галочку.
// Файлы игры не меняются.
using System;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace OpenLauncher
{
    public static class Particles
    {
        /// <summary>Раздел настроек интерфейса Arizona в HKEY_CURRENT_USER. Проверки подставляют сюда свой раздел.</summary>
        internal static string KeyPath = @"Software\ARIZONA GAMES\NG\cef\settings";
        internal const string ValueName = "particles";

        // Вид записи взят у соседних настроек игры: двоичное значение, внутри число обычным текстом.
        private const RegistryValueKind Kind = RegistryValueKind.Binary;
        private static byte[] Encode(bool old) { return Encoding.ASCII.GetBytes(old ? "0" : "1"); }
        private static bool IsOld(object value)
        {
            var bytes = value as byte[];
            return (bytes == null ? Convert.ToString(value) : Encoding.ASCII.GetString(bytes)).Trim('\0', ' ') == "0";
        }

        /// <summary>Настройка есть только у Arizona: где её хранит Rodina, неизвестно.</summary>
        public static bool IsFor(Project project) { return project.Id == "arizona"; }

        /// <summary>Выбраны ли старые частицы. Если записи нет, игра показывает новые.</summary>
        public static bool AreOld()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(KeyPath)) return key != null && IsOld(key.GetValue(ValueName));
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
            catch (IOException) { return false; }
        }

        /// <summary>Записывает выбор. Игра увидит его при следующем запуске. false, если записать не удалось.</summary>
        public static bool TrySet(bool old)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(KeyPath)) key.SetValue(ValueName, Encode(old), Kind);
                return true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
            catch (IOException) { return false; }
        }
    }
}
