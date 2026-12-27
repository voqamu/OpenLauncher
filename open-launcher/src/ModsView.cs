// Окно «Моды». Разметка лежит в ModsWindow.xaml, работа с файлами в Mods.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace OpenLauncher
{
    public sealed class ModsView
    {
        public readonly Window Window;
        /// <summary>Вопрос «да или нет». Проверки подставляют сюда готовый ответ.</summary>
        public Func<string, bool> Confirm;

        private readonly Project project;
        private readonly string game, folder, store;
        private readonly ItemsControl items;
        private readonly TextBlock status;
        private List<ModFile> mods = new List<ModFile>();

        /// <param name="moonLoaderStore">Куда скачивать MoonLoader.</param>
        public ModsView(Project current, string gameFolder, Window owner, string moonLoaderStore)
        {
            project = current;
            game = gameFolder;
            store = moonLoaderStore;
            folder = Mods.FolderOf(gameFolder);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ModsWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Resources.MergedDictionaries.Add(owner.Resources); // общие стили и цвет оформления
            Window.Owner = owner;
            items = Get<ItemsControl>("Items");
            status = Get<TextBlock>("Status");

            items.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                if (button != null && button.Tag is ModFile) Delete((ModFile)button.Tag);
            }));
            // Не Click, а Checked и Unchecked: так срабатывают и мышь, и клавиатура, и экранный диктор.
            RoutedEventHandler switched = (s, e) =>
            {
                var box = e.OriginalSource as CheckBox;
                var mod = box == null ? null : box.Tag as ModFile;
                if (mod != null && mod.Enabled != box.IsChecked) Switch(new[] { mod }, box.IsChecked == true);
            };
            items.AddHandler(ToggleButton.CheckedEvent, switched);
            items.AddHandler(ToggleButton.UncheckedEvent, switched);
            Get<Button>("EnableAll").Click += (s, e) => Switch(mods, true);
            Get<Button>("DisableAll").Click += (s, e) => Switch(mods, false);
            Get<Button>("Add").Click += (s, e) => Browse();
            Get<Button>("AddLibrary").Click += (s, e) => BrowseLibrary();
            Get<Button>("OpenFolder").Click += (s, e) => OpenFolder();
            Get<Button>("GetMoonLoader").Click += async (s, e) => await GetMoonLoaderAsync();
            Get<Button>("GetLibraries").Click += async (s, e) => await GetLibrariesAsync();
            Confirm = text => MessageBox.Show(Window, text, "Моды", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            Window.Drop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) Drop(files);
            };
            Window.Activated += (s, e) => Refresh(); // файлы могли поменять в Проводнике
            Refresh();
        }

        /// <summary>Идёт установка MoonLoader или библиотек. Она продолжается, даже если окно закрыли.</summary>
        public bool Working { get { return !Get<Button>("GetMoonLoader").IsEnabled || !Get<Button>("GetLibraries").IsEnabled; } }

        private T Get<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        private void Refresh()
        {
            var exists = Directory.Exists(folder);
            try { mods = Mods.Find(folder); }
            catch (Exception e) { mods = new List<ModFile>(); Say("Не удалось прочитать папку " + Mods.FolderName + ": " + e.Message); }
            items.ItemsSource = mods;

            var empty = Get<TextBlock>("Empty");
            empty.Text = exists ? "Скриптов пока нет. Нажмите «Добавить скрипт» или перетащите сюда файл .lua." : "В папке игры нет " + Mods.FolderName + ". Нажмите «Установить MoonLoader».";
            empty.Visibility = mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Add").IsEnabled = Get<Button>("AddLibrary").IsEnabled = Get<Button>("OpenFolder").IsEnabled = exists;
            ShowCount();
        }

        private void ShowCount()
        {
            var broken = mods.Count(m => m.Enabled && m.HasProblem);
            Get<TextBlock>("Count").Text = "Включено " + mods.Count(m => m.Enabled) + " из " + mods.Count + (broken > 0 ? ", чего-то не хватает: " + broken : "");
            Get<Button>("EnableAll").IsEnabled = mods.Any(m => !m.Enabled);
            Get<Button>("DisableAll").IsEnabled = mods.Any(m => m.Enabled);
            ShowNeeds();
        }

        /// <summary>Библиотеки, которых не хватает включённым скриптам.</summary>
        private List<string> MissingLibraries()
        {
            return mods.Where(m => m.Enabled).SelectMany(m => m.Missing.Concat(m.MissingOptional)).Distinct().ToList();
        }

        /// <summary>Полоса над списком: чего не хватает для работы скриптов и кнопка, которая это поставит.</summary>
        private void ShowNeeds()
        {
            var ready = MoonLoader.IsInstalled(game);
            var missing = ready ? MissingLibraries() : new List<string>();
            var known = missing.Where(n => LibrarySetup.Find(n) != null).ToList();
            var others = mods.Where(m => m.Enabled).SelectMany(m => m.Missing).Distinct().Where(n => LibrarySetup.Find(n) == null).ToList();
            Get<Button>("GetMoonLoader").Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("GetLibraries").Visibility = known.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("NeedBar").Visibility = !ready || known.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("NeedText").Text = !ready ? "MoonLoader не установлен. Без него скрипты .lua в игре не работают."
                : "Скриптам не хватает библиотек: " + string.Join(", ", known) + ". Лаунчер может их скачать." +
                  (others.Count > 0 ? " Не знает, где взять: " + string.Join(", ", others) + "." : "");
        }

        private void Switch(IEnumerable<ModFile> which, bool enabled)
        {
            var changed = which.Where(m => m.Enabled != enabled).ToList();
            var errors = new List<string>();
            foreach (var m in changed)
            {
                try { Mods.SetEnabled(m, enabled); }
                catch (Exception e) { errors.Add(m.Title + ": " + e.Message); }
                m.NotifyEnabled(); // при ошибке переключатель вернётся обратно
            }
            Mods.RecheckImports(mods, folder);
            ShowCount();
            var what = changed.Count == 1 ? changed[0].Title + (enabled ? ": включён." : ": выключен.") : (enabled ? "Включено скриптов: " : "Выключено скриптов: ") + (changed.Count - errors.Count) + ".";
            Say(errors.Count > 0 ? "Не получилось: " + string.Join("; ", errors) : what + WhenApplied());
        }

        private static string WhenApplied()
        {
            return Launch.IsGameRunning() ? " Игра сейчас запущена, изменение сработает после её перезапуска." : "";
        }

        private void Delete(ModFile mod)
        {
            if (MessageBox.Show(Window, "Удалить «" + mod.Title + "» в корзину?\n\nЕсли скрипт просто не нужен сейчас, его можно выключить.", "Моды",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            try
            {
                Mods.Recycle(mod.FullPath);
                Refresh();
                Say(mod.Title + ": перемещён в корзину." + WhenApplied());
            }
            catch (Exception e) { Refresh(); Say("Не удалось удалить " + mod.Title + ": " + e.Message); }
        }

        private void Browse()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Выберите скрипты", Filter = "Скрипты MoonLoader|*.lua;*.luac", Multiselect = true };
            if (d.ShowDialog(Window) == true) Add(d.FileNames);
        }

        private void BrowseLibrary()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Выберите архив библиотеки или файл init.lua в её папке", Filter = "Библиотеки|*.zip;*.lua;*.luac;*.dll" };
            if (d.ShowDialog(Window) == true) AddLibrary(d.FileName);
        }

        /// <summary>Файлы .lua и .luac считаются скриптами, папки и архивы библиотеками.</summary>
        internal void Drop(string[] files)
        {
            if (!Directory.Exists(folder)) return;
            var scripts = files.Where(f => !Directory.Exists(f) && Path.GetExtension(f).StartsWith(".lua", StringComparison.OrdinalIgnoreCase)).ToList();
            var others = files.Except(scripts).ToList();
            var said = new List<string>();
            if (scripts.Count > 0) { Add(scripts); said.Add(status.Text); }
            foreach (var f in others) { AddLibrary(f); said.Add(status.Text); }
            if (said.Count > 1) Say(string.Join("\n", said));
        }

        internal void AddLibrary(string path)
        {
            if (!Directory.Exists(folder)) return;
            var title = Path.GetFileName(path.TrimEnd('\\'));
            try
            {
                if ((Path.GetFullPath(path) + "\\").StartsWith(Path.GetFullPath(folder) + "\\", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("она уже лежит в папке " + Mods.FolderName);
                using (var source = Libraries.Source.Open(path))
                {
                    var found = Libraries.Find(source, mods.SelectMany(m => m.Missing.Concat(m.MissingOptional)));
                    if (found.Count == 0) throw new ArgumentException("не удалось понять, где в ней библиотека. Распакуйте её и выберите нужный файл .lua или папку с init.lua");
                    using (var ready = new Libraries.Prepared(source, found, folder))
                    {
                        if (ready.New.Count + ready.Different.Count == 0) { Say("Уже установлено: " + Names(ready.Same) + "."); return; }
                        const string rights = "\n\nБиблиотека получает доступ к игре и вашему паролю, ставьте только из надёжных источников.";
                        var chosen = new List<Libraries.Library>();
                        if (ready.New.Count > 0 && Confirm("Добавить в " + Mods.FolderName + "\\" + Libraries.FolderName + ": " + Names(ready.New) + "?" + rights)) chosen.AddRange(ready.New);
                        if (ready.Different.Count > 0 && Confirm("Уже есть, но отличается: " + Names(ready.Different) + ". Заменить? Прежние файлы уйдут в корзину. Другие скрипты могут зависеть от старой версии." + rights)) chosen.AddRange(ready.Different);
                        if (chosen.Count == 0) { Say("Библиотеки не менялись."); return; }
                        ready.Install(chosen, Mods.Recycle);
                        var more = ready.Missing(chosen, folder);
                        Refresh();
                        Say("Добавлено: " + Names(chosen) + "." + (more.Count > 0 ? " Самой библиотеке не хватает: " + string.Join(", ", more) + "." : "") + WhenApplied());
                    }
                }
            }
            catch (InvalidDataException) { Refresh(); Say("Не удалось добавить " + title + ": архив повреждён."); }
            catch (Exception e) { Refresh(); Say("Не удалось добавить " + title + ": " + e.Message.TrimEnd('.') + "."); }
        }

        private static string Names(List<Libraries.Library> libraries)
        {
            return string.Join(", ", libraries.Take(8).Select(l => l.Name)) + (libraries.Count > 8 ? " и ещё " + (libraries.Count - 8) : "");
        }

        private void Add(IEnumerable<string> files)
        {
            if (!Directory.Exists(folder)) return;
            var added = new List<string>();
            var errors = new List<string>();
            foreach (var f in files)
            {
                var name = Path.GetFileName(f);
                try
                {
                    if (Mods.Existing(f, folder) != null && MessageBox.Show(Window, name + " уже установлен. Заменить? Прежний файл уйдёт в корзину.", "Моды",
                        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) continue;
                    Mods.Add(f, folder, Mods.Recycle);
                    added.Add(name);
                }
                catch (Exception e) { errors.Add(name + ": " + e.Message); }
            }
            Refresh();
            var text = added.Count > 0 ? "Добавлено: " + string.Join(", ", added) + ". Скрипт получает доступ к игре и вашему паролю, ставьте только из надёжных источников." + WhenApplied() : "";
            var fresh = mods.Where(m => added.Contains(m.FileName, StringComparer.OrdinalIgnoreCase)).ToList();
            var other = fresh.Where(m => m.HasProblem && m.Missing.Count == 0).Select(m => m.Title + ": " + m.MissingText.Replace("\n", ". ") + ".").ToList();
            if (other.Count > 0) text = string.Join(" ", other) + " " + text;
            var missing = fresh.SelectMany(m => m.Missing).Distinct().ToList();
            if (missing.Count > 0) text = "Не хватает библиотек: " + string.Join(", ", missing) + ". Без них скрипт не запустится, нажмите " + Buttons(missing) + ". " + text;
            if (errors.Count > 0) text = (text + " Не получилось: " + string.Join("; ", errors)).Trim();
            if (text.Length > 0) Say(text);
        }

        /// <summary>Какой кнопкой поставить эти библиотеки.</summary>
        private static string Buttons(List<string> missing)
        {
            var known = missing.Count(n => LibrarySetup.Find(n) != null);
            const string auto = "«Установить библиотеки»", own = "«Добавить библиотеку»";
            return known == missing.Count ? auto : known == 0 ? own : auto + ", а остальные добавьте кнопкой " + own;
        }

        private async Task GetLibrariesAsync()
        {
            var wanted = MissingLibraries();
            var plan = LibrarySetup.Plan(wanted, folder);
            if (plan.Count == 0) { Refresh(); return; }
            var button = Get<Button>("GetLibraries");
            button.IsEnabled = false;
            var set = new List<GameFile>();
            try
            {
                if (plan.Contains(LibraryRelease.Set))
                {
                    Say("Получаю список библиотек...");
                    var names = wanted.Concat(plan.SelectMany(r => r.Needs)).ToList();
                    set = await Task.Run(async () => ModSet.MissingLibraries(await ModSet.ListAsync(project), game, names));
                }
                var size = set.Sum(f => f.Size) + plan.Where(r => r.Files != null).Sum(r => r.Files.Sum(f => f.Size));
                var list = string.Join("\n", plan.Select(r => "• " + (r.Files != null ? r.Title + ", " + r.Site : r.Title + ", с сервера " + project.Title + ": " + string.Join(", ", wanted.Where(n => LibrarySetup.Find(n) == r)))));
                if (!Confirm("Скачать и установить библиотеки?\n\n" + list + "\n\nРазмер: " + (size + 99999) / 100000 / 10.0 + " МБ. Файлы, которые уже есть, не изменятся. Библиотеки получают доступ к игре и вашему паролю."))
                {
                    button.IsEnabled = true;
                    Say("Библиотеки не менялись.");
                    return;
                }
            }
            catch (Exception e)
            {
                button.IsEnabled = true;
                Say("Не удалось получить список библиотек: " + MainView.Reason(e) + ".");
                return;
            }
            var temp = Path.Combine(store, "lib-" + Guid.NewGuid().ToString("N") + ".tmp");
            var added = new List<string>();
            var errors = new List<string>();
            try
            {
                for (var i = 0; i < plan.Count; i++)
                {
                    var release = plan[i];
                    Say("Скачиваю " + release.Title + "...");
                    try
                    {
                        if (release.Files == null)
                        {
                            await Task.Run(() => ModSet.InstallAsync(project, set, game, store, Progress("Скачиваю библиотеки: ")));
                            added.Add(release.Title);
                            continue;
                        }
                        var target = Path.Combine(temp, i.ToString());
                        var path = await Task.Run(() => LibrarySetup.DownloadAsync(release, target));
                        var done = LibrarySetup.Install(release, path, folder,
                            names => Confirm("Уже есть, но с другими файлами: " + names + ". Заменить? Прежние файлы уйдут в корзину."), Mods.Recycle);
                        if (done) added.Add(release.Title);
                    }
                    catch (Exception e) { errors.Add(release.Title + ": " + MainView.Reason(e)); }
                }
            }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                button.IsEnabled = true;
            }
            downloading = false;
            Refresh();
            Say(((added.Count > 0 ? "Установлено: " + string.Join(", ", added) + "." + WhenApplied() : "Библиотеки не менялись.") +
                (errors.Count > 0 ? " Не получилось: " + string.Join("; ", errors) + "." : "")).Trim());
        }

        private async Task GetMoonLoaderAsync()
        {
            if (!Confirm("Установить MoonLoader с библиотеками?\n\nЭто сторонняя программа. Лаунчер скачает тот же набор, что и официальный, с сервера " + project.Title + ", около 30 МБ. Скрипты для неё получают доступ к игре и вашему паролю.")) return;
            var button = Get<Button>("GetMoonLoader");
            button.IsEnabled = false;
            Say("Скачиваю MoonLoader...");
            try
            {
                var note = await MainView.SetUpMoonLoaderAsync(project, game, store, Progress("Скачиваю MoonLoader: "));
                downloading = false;
                Refresh();
                Say("MoonLoader установлен." + note + WhenApplied());
            }
            catch (Exception e) { downloading = false; Say("Не удалось установить MoonLoader: " + MainView.Reason(e) + "."); }
            finally { button.IsEnabled = true; }
        }

        private bool downloading;

        /// <summary>Показывает ход загрузки. Запоздавшая строка не затирает итог.</summary>
        private Action<string> Progress(string what)
        {
            downloading = true;
            return state => Window.Dispatcher.BeginInvoke(new Action(() => { if (downloading) Say(what + state); }));
        }

        private void OpenFolder()
        {
            try { using (Process.Start("explorer.exe", "\"" + folder + "\"")) { } }
            catch (Exception e) { Say("Не удалось открыть папку: " + e.Message); }
        }

        private void Say(string text) { status.Text = text; }
    }
}
