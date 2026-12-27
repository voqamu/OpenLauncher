// Окно «Почему вылетела игра». Разметка в CrashWindow.xaml, разбор журналов в Crash.cs.
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace OpenLauncher
{
    public sealed class CrashView
    {
        public readonly Window Window;
        /// <summary>Игрок нажал «Запустить без скриптов» или «Открыть «Моды»».</summary>
        public bool WantsNoScripts, WantsMods;

        /// <param name="text">Отчёт без личных данных.</param>
        public CrashView(CrashReport report, string text, Window owner)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CrashWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Resources.MergedDictionaries.Add(owner.Resources); // общие стили и цвет оформления
            Window.Owner = owner;

            Get<TextBlock>("Heading").Text = report.Title;
            Get<TextBlock>("Verdict").Text = report.Verdict;
            Get<ItemsControl>("Facts").ItemsSource = report.Facts.Count > 0 ? report.Facts : new[] { "Журналы ничего не объясняют." }.ToList();
            Get<ItemsControl>("Advice").ItemsSource = report.Advice;
            var scripts = report.Who == CulpritKind.Script || report.Who == CulpritKind.Scripts;
            Get<Button>("Mods").Visibility = scripts || report.CanSkipScripts ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("NoScripts").Visibility = report.CanSkipScripts ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Mods").Click += (s, e) => { WantsMods = true; Window.Close(); };
            Get<Button>("NoScripts").Click += (s, e) => { WantsNoScripts = true; Window.Close(); };
            Get<Button>("Copy").Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(text);
                    Get<TextBlock>("Copied").Text = "Отчёт скопирован. Ников, путей и чата в нём нет.";
                }
                catch (COMException) { Get<TextBlock>("Copied").Text = "Буфер обмена занят другой программой, попробуйте ещё раз."; }
            };
        }

        private T Get<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }
    }
}
