// Окно «Что изменится»: файлы обновления с поиском. Разметка в UpdateFilesWindow.xaml, сам перечень в UpdateFiles.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace OpenLauncher
{
    public static class UpdateFilesWindow
    {
        public sealed class Line
        {
            public bool Title { get; set; }
            public string Text { get; set; }
            public string Hint { get; set; }
            public string Date { get; set; }
            public string Size { get; set; }
        }

        public static Window Create(List<FileChange> all, Window owner, ResourceDictionary look)
        {
            var window = (Window)XamlFile.Load("UpdateFilesWindow.xaml");
            window.Resources.MergedDictionaries.Add(look);
            window.Owner = owner;
            window.SourceInitialized += (s, e) => LookView.TitleBar(window);

            var search = (TextBox)window.FindName("Search");
            var files = (ListBox)window.FindName("Files");
            var nothing = (TextBlock)window.FindName("Nothing");
            var kinds = (Panel)window.FindName("Kinds");
            ChangeKind? kind = null;
            Action show = () =>
            {
                var found = UpdateFiles.Find(all, kind, search.Text);
                files.ItemsSource = Lines(found);
                nothing.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            };
            Action<string, ChangeKind?, int> add = (title, k, count) =>
            {
                if (count == 0) return;
                var button = new RadioButton { Content = title + " " + count, IsChecked = k == null };
                button.Checked += (s, e) => { kind = k; show(); };
                kinds.Children.Add(button);
            };
            add(L.T("Все"), null, all.Count);
            foreach (ChangeKind k in Enum.GetValues(typeof(ChangeKind))) add(Tab(k), k, all.Count(c => c.Kind == k));
            search.TextChanged += (s, e) => show();
            window.Loaded += (s, e) => search.Focus();
            show();
            return window;
        }

        internal static List<Line> Lines(List<FileChange> found)
        {
            var lines = new List<Line>();
            foreach (var group in found.GroupBy(c => c.Kind))
            {
                lines.Add(new Line { Title = true, Text = Title(group.Key) + ": " + group.Count(), Hint = Hint(group.Key) });
                lines.AddRange(group.Select(c => new Line { Text = c.Target, Size = c.SizeText, Date = c.Date == null || c.Kind == ChangeKind.Kept ? "" : c.Date.Value.ToString("dd.MM.yyyy") }));
            }
            return lines;
        }

        private static string Tab(ChangeKind kind)
        {
            switch (kind)
            {
                case ChangeKind.New: return L.T("Новые");
                case ChangeKind.Missing: return L.T("Не хватает");
                case ChangeKind.Changed: return L.T("Изменённые");
                case ChangeKind.Own: return L.T("Ваши");
                default: return L.T("Останутся");
            }
        }

        private static string Title(ChangeKind kind)
        {
            switch (kind)
            {
                case ChangeKind.New: return L.T("Новые файлы");
                case ChangeKind.Missing: return L.T("Недостающие файлы");
                case ChangeKind.Changed: return L.T("Изменённые файлы");
                case ChangeKind.Own: return L.T("Файлы, которые вы меняли");
                default: return L.T("Ваши моды и настройки");
            }
        }

        private static string Hint(ChangeKind kind)
        {
            switch (kind)
            {
                case ChangeKind.New: return L.T("В вашей игре их ещё нет.");
                case ChangeKind.Missing: return L.T("Они должны быть в игре, но пропали. Лаунчер их вернёт.");
                case ChangeKind.Changed: return L.T("Заменятся официальными.");
                case ChangeKind.Own: return L.T("Заменятся официальными, а ваши копии останутся в папке {0}.", GameUpdate.BackupFolder);
                default: return L.T("Вы их меняли, поэтому они останутся как есть.");
            }
        }
    }
}
