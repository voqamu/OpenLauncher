// Окно «Сообщить об ошибке». Разметка в ReportWindow.xaml, сам отчёт в Report.cs.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace OpenLauncher
{
    public static class ReportWindow
    {
        /// <param name="open">Открывает страницу в браузере.</param>
        public static Window Create(string details, List<string> names, Window owner, ResourceDictionary look, Action<string> open)
        {
            var window = (Window)XamlFile.Load("ReportWindow.xaml");
            window.Resources.MergedDictionaries.Add(look);
            window.Owner = owner;
            window.SourceInitialized += (s, e) => LookView.TitleBar(window);

            var story = (TextBox)window.FindName("Story");
            var state = (TextBlock)window.FindName("State");
            Button copy = (Button)window.FindName("Copy"), send = (Button)window.FindName("Open");
            ((TextBox)window.FindName("Details")).Text = details;

            Func<bool> toClipboard = () =>
            {
                try { Clipboard.SetText(ProblemReport.Text(story.Text, details, names)); return true; }
                catch (COMException) { state.Text = L.T("Буфер обмена занят другой программой, попробуйте ещё раз."); return false; }
            };
            Action ready = () => copy.IsEnabled = send.IsEnabled = story.Text.Trim().Length > 0;
            story.TextChanged += (s, e) => ready();
            copy.Click += (s, e) => { if (toClipboard()) state.Text = L.T("Отчёт скопирован."); };
            send.Click += (s, e) =>
            {
                if (!toClipboard()) return;
                bool whole;
                var url = ProblemReport.Url(ProblemReport.Title(story.Text, names), ProblemReport.Text(story.Text, details, names), out whole);
                try
                {
                    open(url);
                    state.Text = whole ? L.T("Страница открыта в браузере. Проверьте отчёт и отправьте его там.")
                        : L.T("Страница открыта в браузере. Отчёт длинный, поэтому вставьте его туда сами: Ctrl+V.");
                }
                catch (Exception) { state.Text = L.T("Не удалось открыть браузер. Отчёт скопирован, вставьте его на странице ") + ProblemReport.NewIssue; }
            };
            window.Loaded += (s, e) => story.Focus();
            ready();
            return window;
        }
    }
}
