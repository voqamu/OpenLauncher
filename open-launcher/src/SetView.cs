// Окно набора скриптов: название и какие скрипты в него входят. Разметка в SetWindow.xaml, работа с файлами в ScriptSets.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace OpenLauncher
{
    public sealed class SetView
    {
        public sealed class Row
        {
            public string FileName { get; set; }
            public string Title { get; set; }
            public string Details { get; set; }
            public bool Chosen { get; set; }
        }

        public readonly Window Window;
        /// <summary>Нажата кнопка «Удалить набор».</summary>
        public bool WantsDelete;
        private readonly List<Row> rows;
        private readonly List<ScriptSet> sets;
        private readonly ScriptSet old;

        /// <param name="set">Набор, который меняют. null, если он новый: тогда отмечены включённые сейчас скрипты.</param>
        public SetView(ScriptSet set, List<ScriptSet> all, List<ModFile> mods, Window owner)
        {
            old = set;
            sets = all;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("SetWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Resources.MergedDictionaries.Add(owner.Resources);
            Window.Owner = owner;
            Window.SourceInitialized += (s, e) => LookView.TitleBar(Window);

            rows = Rows(set, mods);
            Get<ItemsControl>("Items").ItemsSource = rows;
            Window.Title = Get<TextBlock>("Heading").Text = set == null ? "Новый набор" : "Изменить набор";
            var name = Get<TextBox>("SetName");
            name.MaxLength = ScriptSet.MaxName;
            name.Text = set == null ? "" : set.Name;
            Get<Button>("Delete").Visibility = set == null ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("Delete").Click += (s, e) => { WantsDelete = true; Window.DialogResult = true; };
            Get<Button>("Save").Click += (s, e) =>
            {
                var problem = Problem();
                Get<TextBlock>("Problem").Text = problem ?? "";
                if (problem == null) Window.DialogResult = true;
            };
            Window.Loaded += (s, e) => { name.Focus(); name.SelectAll(); };
        }

        private T Get<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        /// <summary>Все скрипты из папки, а в конце те, что есть только в наборе.</summary>
        internal static List<Row> Rows(ScriptSet set, List<ModFile> mods)
        {
            var rows = mods.GroupBy(m => m.FileName, StringComparer.OrdinalIgnoreCase).Select(g => new Row
            {
                FileName = g.Key, Title = g.First().Title, Details = g.Key,
                Chosen = set == null ? g.Any(m => m.Enabled) : ScriptSets.Has(set.Files, g.Key)
            }).ToList();
            if (set != null)
                rows.AddRange(set.Files.Where(f => !rows.Any(r => r.FileName.Equals(f, StringComparison.OrdinalIgnoreCase))).ToList()
                    .Select(f => new Row { FileName = f, Title = f, Details = "сейчас его нет в папке", Chosen = true }));
            return rows;
        }

        private string Problem()
        {
            return ScriptSets.Problem(sets, Get<TextBox>("SetName").Text, old) ?? (rows.Any(r => r.Chosen) ? null : "Отметьте хотя бы один скрипт.");
        }

        /// <returns>Набор, каким он должен стать, или null, если игрок передумал. При WantsDelete содержимое не важно.</returns>
        public ScriptSet Ask()
        {
            if (Window.ShowDialog() != true) return null;
            return new ScriptSet { Name = Get<TextBox>("SetName").Text.Trim(), Files = rows.Where(r => r.Chosen).Select(r => r.FileName).ToList() };
        }
    }
}