// Два языка: русский и английский.
//
// Как добавить надпись:
//   1. В коде написать её по-русски внутри L.T("..."). Числа и имена вставляются через {0}, {1}: L.T("Файлов: {0}", n).
//      В файлах .xaml ничего особенного не нужно, русский текст там переводится сам при открытии окна.
//   2. Добавить перевод в English.cs: та же русская строка и английская.
// Если перевод забыт, игрок увидит русский текст, а test.cmd назовёт пропущенную строку.
// Перед текстом, который переводится позже, там, где его показывают, стоит /*L*/, а перед тем, что переводить не нужно, /*ru*/.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;

namespace OpenLauncher
{
    public static class L
    {
        public const string Russian = "ru", English = "en";

        // Языки стран, где лаунчер на русском понятнее, чем на английском.
        private static readonly string[] ReadRussian = { "ru", "uk", "be", "kk", "ky", "uz", "tg", "tk", "tt", "ba", "hy", "az", "ka" };

        /// <summary>Нынешний язык. Меняется до открытия окна, открытое окно само не переводится.</summary>
        public static string Language = Russian;

        public static bool IsEnglish { get { return Language == English; } }

        public static CultureInfo Culture { get { return CultureInfo.GetCultureInfo(IsEnglish ? "en-GB" : "ru-RU"); } }

        /// <summary>Выбор игрока, а если его ещё не было, по настройкам Windows.</summary>
        /// <param name="saved">Из настроек, может быть null.</param>
        /// <param name="windows">Двухбуквенные языки из настроек Windows. Достаточно одного подходящего: у многих Windows на английском, а сами они читают по-русски.</param>
        /// <param name="used">Лаунчером уже пользовались: до версии 1.5 он был только на русском, поэтому сам язык не меняется.</param>
        public static string Choose(string saved, IEnumerable<string> windows, bool used)
        {
            if (saved == Russian || saved == English) return saved;
            return used || windows.Any(ReadRussian.Contains) ? Russian : English;
        }

        /// <summary>Язык окон Windows, формат дат и язык для старых программ: 1251 это кириллица.</summary>
        public static string[] OfWindows()
        {
            return new[] { CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, CultureInfo.CurrentCulture.TwoLetterISOLanguageName, System.Text.Encoding.Default.CodePage == 1251 ? Russian : "" };
        }

        public static string T(string russian)
        {
            string english;
            return IsEnglish && EnglishTexts.All.TryGetValue(russian, out english) ? english : russian;
        }

        public static string T(string russian, params object[] values) { return string.Format(Culture, T(russian), values); }

        /// <summary>Переводит разметку окна: все русские значения свойств и текст внутри тегов.</summary>
        public static void Translate(XmlNode node)
        {
            if (!IsEnglish) return;
            if (node is XmlText) node.Value = T(node.Value);
            if (node.Attributes != null) foreach (XmlAttribute a in node.Attributes) a.Value = T(a.Value);
            foreach (XmlNode child in node.ChildNodes) Translate(child);
        }
    }
}
