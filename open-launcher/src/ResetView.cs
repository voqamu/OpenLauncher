// Окно «Сбросить игру»: полный перечень того, что изменится. Разметка в ResetWindow.xaml, работа с файлами в Reset.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace OpenLauncher
{
    public sealed class ResetView
    {
        public sealed class Line
        {
            public string Text { get; set; }
            public bool Title { get; set; }
        }

        public readonly Window Window;
        private readonly ResetPlan plan;
        private readonly CheckBox settings;

        /// <param name="beside">Игру поставил этот лаунчер. Иначе окно предупредит, что папка чужая.</param>
        public ResetView(Project project, ResetPlan resetPlan, bool beside, Window owner)
        {
            plan = resetPlan;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ResetWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Resources.MergedDictionaries.Add(owner.Resources); // общие стили и цвет оформления
            Window.Owner = owner;
            settings = Get<CheckBox>("WithSettings");

            Get<TextBlock>("Heading").Text = "Вернуть чистую игру " + project.Title + "?";
            Get<TextBox>("GameFolder").Text = plan.Game;
            var foreign = Get<TextBlock>("Foreign");
            foreign.Text = "Эта игра лежит не в папке лаунчера. Сброс изменит именно её, в том числе для официального лаунчера, если он запускает игру отсюда.";
            foreign.Visibility = beside ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("SettingsText").Text = "Сбросить и настройки в папке игры, файлов: " + plan.SettingsCount;
            settings.Visibility = plan.SettingsCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            settings.Checked += (s, e) => Show();
            settings.Unchecked += (s, e) => Show();
            Get<Button>("Reset").Click += (s, e) => Window.DialogResult = true;
            Show();
        }

        /// <returns>null, если игрок отказался, иначе нужно ли сбросить и настройки.</returns>
        public bool? Ask()
        {
            return Window.ShowDialog() == true ? settings.IsChecked == true : (bool?)null;
        }

        private T Get<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        private void Show()
        {
            var with = settings.IsChecked == true;
            var files = plan.Files(with);
            var remove = plan.Remove(with);
            Get<ListBox>("Files").ItemsSource = Lines(plan, with);
            Get<Button>("Reset").IsEnabled = remove.Count + files.Download.Count > 0;
            Get<TextBlock>("Summary").Text = (remove.Count > 0 ? "В папку " + GameUpdate.BackupFolder + " рядом с лаунчером уйдёт файлов: " + remove.Count + " (" + Size(remove.Sum(e => e.Size)) + "). Оттуда их можно вернуть. " : "") +
                (files.Download.Count > 0 ? "С сервера проекта скачается файлов: " + files.Download.Count + " (" + Size(files.Size) + ")." : "Файлы игры целы, скачивать ничего не нужно.");

            var own = plan.Of(ExtraKind.Own).Count;
            Get<TextBlock>("Stays").Text = "Останутся на месте: журналы, чат-логи и скриншоты" + (own > 0 ? " (файлов: " + own + ")" : "") + (with || plan.SettingsCount == 0 ? "" : ", настройки") +
                ". Папка «Документы» и ники не затрагиваются." + (plan.Links.Count > 0 ? " Пропущены ссылки на другие места: " + string.Join(", ", plan.Links.Take(3)) + (plan.Links.Count > 3 ? " и ещё " + (plan.Links.Count - 3) : "") + "." : "");
        }

        internal static List<Line> Lines(ResetPlan plan, bool settings)
        {
            var lines = new List<Line>();
            Action<string, IEnumerable<string>> add = (title, names) =>
            {
                var all = names.ToList();
                if (all.Count == 0) return;
                lines.Add(new Line { Text = title + ": " + all.Count, Title = true });
                lines.AddRange(all.Select(n => new Line { Text = n }));
            };
            Func<ExtraKind, IEnumerable<string>> extras = kind => plan.Of(kind).Select(e => e.Target);
            // Моды последними: одних библиотек бывает несколько сотен, и остальное за ними было бы не найти.
            add("Убрать сторонние плагины", extras(ExtraKind.Plugin));
            add("Убрать лишние файлы", extras(ExtraKind.Other));
            if (settings) add("Убрать настройки", extras(ExtraKind.Setting));
            var update = plan.Files(settings);
            add("Заменить официальными, ваши останутся в копии", update.Own.Select(f => f.Target));
            add("Обновить", update.Download.Except(update.Own).Where(f => System.IO.File.Exists(System.IO.Path.Combine(plan.Game, f.Target))).Select(f => f.Target));
            add("Вернуть недостающие", update.Download.Where(f => !System.IO.File.Exists(System.IO.Path.Combine(plan.Game, f.Target))).Select(f => f.Target));
            add("Убрать MoonLoader, скрипты и моды", extras(ExtraKind.Mod));
            return lines;
        }

        private static string Size(long bytes)
        {
            return bytes < 1000000 ? (bytes + 999) / 1000 + " КБ" : (bytes + 999999) / 1000000 + " МБ";
        }
    }
}
