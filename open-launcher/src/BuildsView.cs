// Раздел «Сборки» и его окна. Только вид: что делать по кнопкам, решает BuildWork.cs, работа с файлами в Builds.cs и Share.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace OpenLauncher
{
    public sealed class BuildRow
    {
        public GameBuild Build;
        /// <summary>Полный путь или null, если игры там сейчас нет.</summary>
        public string Path;

        public string Name { get { return Build.Name; } }
        public bool Current { get; set; }
        public bool Missing { get { return Path == null; } }
        /// <summary>Сколько занимают отличия невыбранной лёгкой сборки.</summary>
        public long Size;
        public string Where { get { return Path != null && Build.Id != null && !Build.Active ? L.T("Хранятся только отличия от игры, {0}", Share.SizeText(Size)) : Path ?? L.T("Игра не найдена: {0}. Возможно, отключён диск или папку перенесли", Build.Folder); } }
        public string ChooseName { get { return L.T("Выбрать сборку {0}", Name); } }
    }

    public sealed class BuildsView
    {
        public readonly UserControl View;
        /// <summary>Кнопки строки: select, rename, open, remove.</summary>
        public event Action<string, BuildRow> RowPressed;
        /// <summary>Кнопки внизу: Create, AddFolder, ShareBuild, ImportBuild.</summary>
        public event Action<string> Pressed;

        public BuildsView()
        {
            View = (UserControl)XamlFile.Load("BuildsPanel.xaml");
            Get<ItemsControl>("Items").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                if (button != null && button.Tag is BuildRow && RowPressed != null) RowPressed((string)button.CommandParameter, (BuildRow)button.Tag);
            }));
            foreach (var n in new[] { "Create", "AddFolder", "ShareBuild", "ImportBuild" })
            {
                var name = n;
                Get<Button>(name).Click += (s, e) => { if (Pressed != null) Pressed(name); };
            }
            Show(new List<BuildRow>(), L.T("Ищу игру..."), true, false); // кнопки оживут, когда лаунчер найдёт игру
        }

        private T Get<T>(string name) where T : class { return (T)View.FindName(name); }

        /// <param name="busy">Идёт работа с файлами: кнопки не нажимаются.</param>
        /// <param name="hasGame">Есть из чего делать копию.</param>
        public void Show(List<BuildRow> rows, string empty, bool busy, bool hasGame)
        {
            Get<ItemsControl>("Items").ItemsSource = rows;
            Get<ItemsControl>("Items").IsEnabled = Get<Button>("AddFolder").IsEnabled = Get<Button>("ImportBuild").IsEnabled = !busy;
            Get<Button>("Create").IsEnabled = Get<Button>("ShareBuild").IsEnabled = !busy && hasGame;
            Get<TextBlock>("Empty").Text = rows.Count == 0 ? empty : "";
        }
    }

    /// <summary>Что показать в окне новой сборки и что ответил игрок.</summary>
    public sealed class BuildQuestion
    {
        public string Heading, Button, Info = "", FullInfo = "", Warning = "";
        public bool CanBeLight;       // предложить на выбор лёгкую сборку или полную копию
        public bool Full;
        public List<GameBuild> Others;
        public GameBuild Old;         // сборка, которую переименовывают
        public bool WithKinds;        // спросить, копия с модами или чистая игра
        public string Name;
        public bool Clean;
    }

    public static class BuildWindow
    {
        /// <returns>false, если игрок передумал. Ответ остаётся в самом вопросе.</returns>
        public static bool Ask(BuildQuestion q, Window owner)
        {
            var window = Create(q, owner);
            return window.ShowDialog() == true;
        }

        public static Window Create(BuildQuestion q, Window owner)
        {
            var window = (Window)XamlFile.Load("BuildWindow.xaml");
            window.Resources.MergedDictionaries.Add(owner.Resources);
            window.Owner = owner;
            window.SourceInitialized += (s, e) => LookView.TitleBar(window);
            Func<string, TextBlock> text = name => (TextBlock)window.FindName(name);
            text("Heading").Text = q.Heading;
            var full = (CheckBox)window.FindName("FullCopy");
            full.Visibility = q.CanBeLight ? Visibility.Visible : Visibility.Collapsed;
            full.IsChecked = q.Full;
            Action info = () =>
            {
                text("Info").Text = full.IsChecked == true ? q.FullInfo : q.Info;
                text("Info").Visibility = text("Info").Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            };
            full.Checked += (s, e) => info();
            full.Unchecked += (s, e) => info();
            info();
            text("Warning").Text = q.Warning;
            text("Warning").Visibility = q.Warning.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            ((StackPanel)window.FindName("Options")).Visibility = q.WithKinds ? Visibility.Visible : Visibility.Collapsed;
            var clean = (RadioButton)window.FindName("Clean");
            Action kind = () => text("KindText").Text = clean.IsChecked == true
                ? L.T("Официальная игра без MoonLoader, скриптов и модов. Чего не хватает, скачается с сервера.")
                : L.T("Всё как сейчас, со скриптами и их настройками. Прежняя сборка останется такой, какая она сейчас.");
            clean.Checked += (s, e) => kind();
            clean.Unchecked += (s, e) => kind();
            kind();
            var box = (TextBox)window.FindName("BuildName");
            box.MaxLength = GameBuild.MaxName;
            box.Text = q.Name;
            var ok = (Button)window.FindName("Ok");
            ok.Content = q.Button;
            ok.Click += (s, e) =>
            {
                var problem = Builds.Problem(q.Others, box.Text, q.Old);
                text("Problem").Text = problem ?? "";
                if (problem != null) return;
                q.Name = box.Text.Trim();
                q.Clean = clean.IsChecked == true;
                q.Full = full.IsChecked == true;
                window.DialogResult = true;
            };
            window.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return window;
        }
    }

    public static class ShareWindow
    {
        /// <returns>false, если игрок передумал. Выбор остаётся в самом плане.</returns>
        public static bool Ask(SharePlan plan, string name, Window owner) { return Create(plan, name, owner).ShowDialog() == true; }

        public static Window Create(SharePlan plan, string name, Window owner)
        {
            var window = (Window)XamlFile.Load("ShareWindow.xaml");
            window.Resources.MergedDictionaries.Add(owner.Resources);
            window.Owner = owner;
            window.SourceInitialized += (s, e) => LookView.TitleBar(window);
            Func<string, TextBlock> text = n => (TextBlock)window.FindName(n);
            text("Heading").Text = L.T("Поделиться сборкой «{0}»", name);
            text("Skipped").Text = L.T("Из настроек берутся только цвета, худ и графика. Не попадут остальные настройки, журналы и другие личные файлы: {0}.", plan.Skipped);
            var items = (ItemsControl)window.FindName("Items");
            items.ItemsSource = plan.Items;
            var save = (Button)window.FindName("Save");
            Action total = () =>
            {
                var chosen = plan.Items.Where(i => i.Chosen).ToList();
                text("Total").Text = chosen.Count == 0 ? L.T("Отметьте хотя бы одну строку.")
                    : L.T("Файлов: {0}, до сжатия {1}.", chosen.Sum(i => i.Files.Count), Share.SizeText(chosen.Sum(i => i.Size))) +
                      (chosen.Any(i => i.Warning.Length > 0) ? " " + L.T("Проверьте отмеченные файлы с предупреждением: друг увидит всё, что в них написано.") : "");
                save.IsEnabled = chosen.Count > 0;
            };
            // Привязка записывает выбор раньше, чем событие доходит до списка.
            items.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => total()));
            save.Click += (s, e) => window.DialogResult = true;
            total();
            return window;
        }
    }
}
