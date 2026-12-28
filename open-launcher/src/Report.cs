// «Сообщить об ошибке»: собирает отчёт без ников и путей и готовит ссылку на новое обращение на GitHub.
// Сам лаунчер ничего не отправляет: страницу открывает и кнопку на ней нажимает игрок. Окно в ReportView.cs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenLauncher
{
    public static class ProblemReport
    {
        public const string NewIssue = "https://github.com/voqamu/OpenLauncher/issues/new";

        /// <summary>Более длинные ссылки Windows может не открыть. Одна русская буква занимает в ссылке шесть знаков.</summary>
        public const int MaxUrl = 2000;

        /// <summary>Что лаунчер добавляет к рассказу игрока. Это же видно в окне до отправки.</summary>
        /// <param name="last">Последнее важное сообщение лаунчера или пусто.</param>
        /// <param name="crash">Разбор вылета игры или пусто.</param>
        /// <param name="log">Последняя запись из журнала сбоев лаунчера или пусто.</param>
        public static string Details(string version, string project, bool portable, string last, string crash, string log, IEnumerable<string> names)
        {
            var parts = new List<string>
            {
                "Open Launcher " + version + ", Windows " + Environment.OSVersion.Version.ToString(3) + ", " + project + ", " + L.Language + (portable ? ", portable" : "")
            };
            if (!string.IsNullOrEmpty(last)) parts.Add(L.T("Последнее сообщение лаунчера: ") + last);
            if (!string.IsNullOrEmpty(crash)) parts.Add(crash);
            if (!string.IsNullOrEmpty(log)) parts.Add(L.T("Последний сбой лаунчера:") + "\r\n" + log);
            return Privacy.Clean(string.Join("\r\n\r\n", parts), names).Trim();
        }

        /// <summary>Отчёт целиком. Подробности стоят в рамке, чтобы GitHub показал их как есть.</summary>
        public static string Text(string story, string details, IEnumerable<string> names)
        {
            // Без косой черты GitHub принял бы «<путь>» за разметку и скрыл.
            return Privacy.Clean(story.Trim(), names).Replace("<", "\\<") + "\r\n\r\n```\r\n" + details.Replace("```", "'''") + "\r\n```";
        }

        /// <summary>Первая строка рассказа, не длиннее 60 знаков.</summary>
        public static string Title(string story, IEnumerable<string> names)
        {
            var line = Privacy.Clean(story, names).Split('\r', '\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "";
            if (line.Length <= 60) return line;
            line = line.Substring(0, 59);
            if (char.IsHighSurrogate(line[58])) line = line.Substring(0, 58); // не разрезать смайлик пополам
            return line.TrimEnd() + "…";
        }

        /// <param name="whole">Поместился ли отчёт в ссылку. Если нет, игрок вставит его сам из буфера обмена.</param>
        public static string Url(string title, string text, out bool whole)
        {
            var start = NewIssue + "?title=" + Uri.EscapeDataString(title) + "&body=";
            var url = start + Uri.EscapeDataString(text);
            whole = url.Length <= MaxUrl;
            return whole ? url : start + Uri.EscapeDataString(L.T("Удалите эту строку и нажмите Ctrl+V: отчёт уже скопирован."));
        }
    }
}
