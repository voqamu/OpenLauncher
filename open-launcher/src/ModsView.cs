// Раздел «Моды». Разметка лежит в ModsPanel.xaml, работа с файлами в Mods.cs, наборы в ScriptSets.cs.
using System;
using System.Collections.Generic;
using System.ComponentModel;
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
    /// <summary>Строка набора: включён ли он, видно по самим файлам, отдельно это не хранится.</summary>
    public sealed class SetRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public ScriptSet Set;
        private int on, total;

        public string Name { get { return Set.Name; } }
        /// <summary>Включены все скрипты набора, которые есть в папке.</summary>
        public bool On { get { return total > 0 && on == total; } }
        public bool CanSwitch { get { return total > 0; } }
        public string Details { get { return total == 0 ? L.T("этих скриптов сейчас нет в папке") : on > 0 && on < total ? L.T("включено ") + on + L.T(" из ") + total : L.T("скриптов: ") + total; } }
        public string Hint { get { return string.Join("\n", Set.Files.Take(15)) + (Set.Files.Count > 15 ? L.T("\nи ещё {0}", Set.Files.Count - 15) : ""); } }
        public string SwitchName { get { return L.T("Включить набор ") + Name; } }
        public string EditName { get { return L.T("Изменить набор ") + Name; } }

        public void Count(List<ModFile> mods)
        {
            var files = Set.In(mods).GroupBy(m => m.FileName, StringComparer.OrdinalIgnoreCase).ToList();
            total = files.Count;
            on = files.Count(g => g.Any(m => m.Enabled));
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); // всё сразу. При ошибке переключатель вернётся обратно
        }
    }

    public sealed class ModsView
    {
        public readonly UserControl View;
        /// <summary>Главное окно, поверх него открываются вопросы и выбор файлов.</summary>
        private readonly Window Window;
        /// <summary>Вопрос «да или нет». Проверки подставляют сюда готовый ответ.</summary>
        public Func<string, bool> Confirm;
        /// <summary>Окно набора: сам набор (null, если новый) и остальные. Возвращает null, если игрок передумал, или набор без Files, если его нужно удалить. Проверки подставляют готовый ответ.</summary>
        public Func<ScriptSet, List<ScriptSet>, ScriptSet> AskSet;

        private readonly Project project;
        public string Game { get { return game; } }
        /// <summary>Сколько включённых скриптов не запустится. Это же число стоит на вкладке.</summary>
        public int Broken { get { return mods.Count(m => m.Enabled && m.HasProblem); } }
        public event Action<int> Counted;
        private string build = "";
        /// <summary>Название сборки, скрипты которой показаны. Пусто, если сборка одна.</summary>
        public string Build { set { if (build == value) return; build = value; ShowCount(); } }
        private readonly string game, folder, store, launcher;
        private readonly ItemsControl items;
        private readonly TextBlock status;
        private List<ModFile> mods = new List<ModFile>();
        private GameScripts known;                       // наборы и «как было». null, если файл с ними не прочитался
        private List<SetRow> sets = new List<SetRow>();

        /// <param name="moonLoaderStore">Куда скачивать MoonLoader.</param>
        /// <param name="launcherFolder">Где лежит файл с наборами.</param>
        public ModsView(Project current, string gameFolder, Window owner, string moonLoaderStore, string launcherFolder)
        {
            launcher = launcherFolder;
            project = current;
            game = gameFolder;
            store = moonLoaderStore;
            folder = Mods.FolderOf(gameFolder);
            View = (UserControl)XamlFile.Load("ModsPanel.xaml");
            Window = owner;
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
            var setItems = Get<ItemsControl>("Sets");
            setItems.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                if (button != null && button.Tag is SetRow) EditSet(((SetRow)button.Tag).Set);
            }));
            RoutedEventHandler setSwitched = (s, e) =>
            {
                var box = e.OriginalSource as CheckBox;
                var row = box == null ? null : box.Tag as SetRow;
                if (row != null && row.On != box.IsChecked) SwitchSet(row.Set, box.IsChecked == true);
            };
            setItems.AddHandler(ToggleButton.CheckedEvent, setSwitched);
            setItems.AddHandler(ToggleButton.UncheckedEvent, setSwitched);
            Get<Button>("NewSet").Click += (s, e) => EditSet(null);
            Get<Button>("RestoreScripts").Click += (s, e) => Restore();
            AskSet = (set, all) =>
            {
                var view = new SetView(set, all, mods, Window);
                var answer = view.Ask();
                return view.WantsDelete ? new ScriptSet { Name = set.Name } : answer;
            };
            Get<Button>("Add").Click += (s, e) => Browse();
            Get<Button>("AddLibrary").Click += (s, e) => BrowseLibrary();
            Get<Button>("OpenFolder").Click += (s, e) => OpenFolder();
            Get<Button>("GetMoonLoader").Click += async (s, e) => await GetMoonLoaderAsync();
            Get<Button>("GetLibraries").Click += async (s, e) => await GetLibrariesAsync();
            Confirm = text => AskView.Ask(Window, Window.Resources, text, false);
            View.Drop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) Drop(files);
            };
            Refresh();
        }

        /// <summary>Идёт установка MoonLoader или библиотек. Она продолжается, даже если открыт другой раздел.</summary>
        public bool Working { get { return !Get<Button>("GetMoonLoader").IsEnabled || !Get<Button>("GetLibraries").IsEnabled; } }

        private T Get<T>(string name) where T : class
        {
            return (T)View.FindName(name);
        }

        /// <summary>Перечитывает папку: файлы могли поменять в Проводнике.</summary>
        public void Refresh()
        {
            var exists = Directory.Exists(folder);
            try { mods = Mods.Find(folder); }
            catch (Exception e) { mods = new List<ModFile>(); Say(L.T("Не удалось прочитать папку ") + Mods.FolderName + ": " + e.Message); }
            mods = mods.OrderByDescending(m => m.Enabled && m.HasProblem).ToList(); // то, что нужно исправить, сверху
            items.ItemsSource = mods;
            LoadSets();

            var empty = Get<TextBlock>("Empty");
            empty.Text = exists ? L.T("Скриптов пока нет. Нажмите «Добавить скрипт» или перетащите сюда файл .lua.") : L.T("В папке игры нет ") + Mods.FolderName + L.T(". Нажмите «Установить MoonLoader».");
            empty.Visibility = mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Add").IsEnabled = Get<Button>("AddLibrary").IsEnabled = Get<Button>("OpenFolder").IsEnabled = exists;
            ShowCount();
        }

        private void ShowCount()
        {
            if (Counted != null) Counted(Broken);
            Get<TextBlock>("Count").Text = L.T("включено ") + mods.Count(m => m.Enabled) + L.T(" из ") + mods.Count + (build.Length > 0 ? L.T(", сборка «{0}»", build) : "");
            Get<TextBlock>("Ready").Visibility = MoonLoader.IsInstalled(game) ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("EnableAll").IsEnabled = mods.Any(m => !m.Enabled);
            Get<Button>("DisableAll").IsEnabled = mods.Any(m => m.Enabled);
            foreach (var row in sets) row.Count(mods);
            Get<Button>("RestoreScripts").Visibility = known != null && !ScriptSets.Plan(known, mods).IsEmpty ? Visibility.Visible : Visibility.Collapsed;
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
            Get<TextBlock>("NeedText").Text = !ready ? L.T("MoonLoader не установлен. Без него скрипты .lua в игре не работают.")
                : L.T("Скриптам не хватает библиотек: ") + string.Join(", ", known) + L.T(". Лаунчер может их скачать.") +
                  (others.Count > 0 ? L.T(" Не знает, где взять: ") + string.Join(", ", others) + "." : "");
        }

        private void Switch(IEnumerable<ModFile> which, bool enabled)
        {
            var changed = which.Where(m => m.Enabled != enabled).ToList();
            var none = new List<ModFile>();
            Change(enabled ? changed : none, enabled ? none : changed, done =>
                changed.Count == 1 ? changed[0].Title + (enabled ? L.T(": включён.") : L.T(": выключен.")) : (enabled ? L.T("Включено скриптов: ") : L.T("Выключено скриптов: ")) + done + ".");
        }

        /// <summary>Выключает одни скрипты и включает другие. Перед этим запоминает, как было.</summary>
        /// <param name="what">Что сказать, если всё получилось. Получает число изменённых скриптов.</param>
        private void Change(List<ModFile> enable, List<ModFile> disable, Func<int, string> what)
        {
            if (enable.Count + disable.Count == 0) return;
            var note = Remember();
            var errors = new List<string>();
            foreach (var m in disable.Concat(enable).ToList())
            {
                try { Mods.SetEnabled(m, !m.Enabled); }
                catch (Exception e) { errors.Add(m.Title + ": " + e.Message); }
                m.NotifyEnabled(); // при ошибке переключатель вернётся обратно
            }
            Mods.RecheckImports(mods, folder);
            ShowCount();
            Say((errors.Count > 0 ? L.T("Не получилось: ") + string.Join("; ", errors) + "." : what(enable.Count + disable.Count) + WhenApplied()) + note);
        }

        // ---------- Наборы и «Вернуть как было» ----------

        private void LoadSets()
        {
            try { known = ScriptSets.Load(launcher, game); }
            catch (Exception e) { known = null; Say(L.T("Не удалось прочитать наборы скриптов: ") + e.Message); }
            sets = known == null ? new List<SetRow>() : known.Sets.Select(s => new SetRow { Set = s }).ToList();
            Get<ItemsControl>("Sets").ItemsSource = sets;
            Get<Border>("SetsList").Visibility = sets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("SetsHint").Visibility = sets.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("NewSet").IsEnabled = known != null && mods.Count > 0;
            Get<Border>("SetsBar").Visibility = mods.Count > 0 || sets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Запоминает нынешнее состояние, если нужно. Неудача не мешает менять скрипты, но о ней говорится.</summary>
        private string Remember()
        {
            try
            {
                ScriptSets.Remember(launcher, game, mods);
                known = ScriptSets.Load(launcher, game);
                return "";
            }
            catch (Exception e) { return L.T(" Запомнить, как было, не удалось: ") + e.Message; }
        }

        private void SwitchSet(ScriptSet set, bool enabled)
        {
            var which = ScriptSets.ToSwitch(set.In(mods), enabled);
            var none = new List<ModFile>();
            Change(enabled ? which : none, enabled ? none : which, done => (enabled ? L.T("Набор «{0}» включён, изменено скриптов: {1}.", set.Name, done) : L.T("Набор «{0}» выключен, изменено скриптов: {1}.", set.Name, done)));
        }

        private void EditSet(ScriptSet set)
        {
            var answer = AskSet(set, known.Sets);
            if (answer == null) return;
            var delete = answer.Files == null;
            if (delete && !Confirm(L.T("Удалить набор «{0}»?\n\nСами скрипты останутся такими, как сейчас.", set.Name))) return;
            try
            {
                ScriptSets.Update(launcher, game, g =>
                {
                    var at = set == null ? -1 : g.Sets.FindIndex(s => s.Name == set.Name);
                    if (at >= 0) g.Sets.RemoveAt(at);
                    if (!delete) g.Sets.Insert(at >= 0 ? at : g.Sets.Count, answer);
                });
                Refresh();
                Say(delete ? L.T("Набор «{0}» удалён, скрипты не изменились.", set.Name) : L.T("Набор «{0}» сохранён, скрипты не изменились.", answer.Name));
            }
            catch (Exception e) { Refresh(); Say(L.T("Не удалось сохранить набор: ") + e.Message); }
        }

        /// <summary>Возвращает скрипты к состоянию до изменений. Сначала показывает, что поменяется.</summary>
        public void Restore()
        {
            Refresh();
            var plan = known == null ? new RestorePlan() : ScriptSets.Plan(known, mods);
            if (plan.IsEmpty) { Say(L.T("Скрипты уже такие, как были.")); return; }
            var saved = plan.Saved.ToLocalTime();
            if (!Confirm(L.T("Вернуть скрипты как было {0} в {1}?", saved.ToString("d MMMM", L.Culture), saved.ToString("HH:mm")) + "\n\n" +
                (plan.Enable.Count > 0 ? L.T("Включатся: ") + Titles(plan.Enable) + ".\n" : "") + (plan.Disable.Count > 0 ? L.T("Выключатся: ") + Titles(plan.Disable) + ".\n" : "") +
                (plan.Lost.Count > 0 ? L.T("Этих файлов больше нет, посмотрите в корзине: ") + string.Join(", ", plan.Lost.Take(8)) + (plan.Lost.Count > 8 ? L.T(" и ещё {0}", plan.Lost.Count - 8) : "") + ".\n" : "") +
                L.T("\nСами файлы не удаляются и не меняются."))) return;
            Change(plan.Enable, plan.Disable, done => L.T("Скрипты снова как были, изменено: ") + done + ".");
        }

        private static string Titles(List<ModFile> which)
        {
            return string.Join(", ", which.Take(12).Select(m => m.Title)) + (which.Count > 12 ? L.T(" и ещё {0}", which.Count - 12) : "");
        }

        private static string WhenApplied()
        {
            return Launch.IsGameRunning() ? L.T(" Игра сейчас запущена, изменение сработает после её перезапуска.") : "";
        }

        private void Delete(ModFile mod)
        {
            if (!Confirm(L.T("Удалить «{0}» в корзину?\n\nЕсли скрипт просто не нужен сейчас, его можно выключить.", mod.Title))) return;
            var note = Remember();
            try
            {
                Mods.Recycle(mod.FullPath);
                Refresh();
                Say(mod.Title + L.T(": перемещён в корзину.") + WhenApplied() + note);
            }
            catch (Exception e) { Refresh(); Say(L.T("Не удалось удалить ") + mod.Title + ": " + e.Message); }
        }

        private void Browse()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Выберите скрипты"), Filter = L.T("Скрипты MoonLoader|*.lua;*.luac"), Multiselect = true };
            if (d.ShowDialog(Window) == true) Add(d.FileNames);
        }

        private void BrowseLibrary()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Выберите архив библиотеки или файл init.lua в её папке"), Filter = L.T("Библиотеки|*.zip;*.lua;*.luac;*.dll") };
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
                if ((Path.GetFullPath(path) + "\\").StartsWith(Path.GetFullPath(folder) + "\\", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(L.T("она уже лежит в папке ") + Mods.FolderName);
                using (var source = Libraries.Source.Open(path))
                {
                    var found = Libraries.Find(source, mods.SelectMany(m => m.Missing.Concat(m.MissingOptional)));
                    if (found.Count == 0) throw new ArgumentException(L.T("не удалось понять, где в ней библиотека. Распакуйте её и выберите нужный файл .lua или папку с init.lua"));
                    using (var ready = new Libraries.Prepared(source, found, folder))
                    {
                        if (ready.New.Count + ready.Different.Count == 0) { Say(L.T("Уже установлено: ") + Names(ready.Same) + "."); return; }
                        var rights = L.T("\n\nБиблиотека получает доступ к игре и вашему паролю, ставьте только из надёжных источников.");
                        var chosen = new List<Libraries.Library>();
                        if (ready.New.Count > 0 && Confirm(L.T("Добавить в ") + Mods.FolderName + "\\" + Libraries.FolderName + ": " + Names(ready.New) + "?" + rights)) chosen.AddRange(ready.New);
                        if (ready.Different.Count > 0 && Confirm(L.T("Уже есть, но отличается: ") + Names(ready.Different) + L.T(". Заменить? Прежние файлы уйдут в корзину. Другие скрипты могут зависеть от старой версии.") + rights)) chosen.AddRange(ready.Different);
                        if (chosen.Count == 0) { Say(L.T("Библиотеки не менялись.")); return; }
                        ready.Install(chosen, Mods.Recycle);
                        var more = ready.Missing(chosen, folder);
                        Refresh();
                        Say(L.T("Добавлено: ") + Names(chosen) + "." + (more.Count > 0 ? L.T(" Самой библиотеке не хватает: ") + string.Join(", ", more) + "." : "") + WhenApplied());
                    }
                }
            }
            catch (InvalidDataException) { Refresh(); Say(L.T("Не удалось добавить ") + title + L.T(": архив повреждён.")); }
            catch (Exception e) { Refresh(); Say(L.T("Не удалось добавить ") + title + ": " + e.Message.TrimEnd('.') + "."); }
        }

        private static string Names(List<Libraries.Library> libraries)
        {
            return string.Join(", ", libraries.Take(8).Select(l => l.Name)) + (libraries.Count > 8 ? L.T(" и ещё {0}", libraries.Count - 8) : "");
        }

        private void Add(IEnumerable<string> files)
        {
            if (!Directory.Exists(folder)) return;
            var added = new List<string>();
            var errors = new List<string>();
            var note = Remember(); // новый скрипт тоже может сломать игру
            foreach (var f in files)
            {
                var name = Path.GetFileName(f);
                try
                {
                    if (Mods.Existing(f, folder) != null && !Confirm(name + L.T(" уже установлен. Заменить? Прежний файл уйдёт в корзину."))) continue;
                    Mods.Add(f, folder, Mods.Recycle);
                    added.Add(name);
                }
                catch (Exception e) { errors.Add(name + ": " + e.Message); }
            }
            Refresh();
            var text = added.Count > 0 ? L.T("Добавлено: ") + string.Join(", ", added) + L.T(". Скрипт получает доступ к игре и вашему паролю, ставьте только из надёжных источников.") + WhenApplied() : "";
            var fresh = mods.Where(m => added.Contains(m.FileName, StringComparer.OrdinalIgnoreCase)).ToList();
            var other = fresh.Where(m => m.HasProblem && m.Missing.Count == 0).Select(m => m.Title + ": " + m.MissingText.Replace("\n", ". ") + ".").ToList();
            if (other.Count > 0) text = string.Join(" ", other) + " " + text;
            var missing = fresh.SelectMany(m => m.Missing).Distinct().ToList();
            if (missing.Count > 0) text = L.T("Не хватает библиотек: ") + string.Join(", ", missing) + L.T(". Без них скрипт не запустится, нажмите ") + Buttons(missing) + ". " + text;
            if (errors.Count > 0) text = (text + L.T(" Не получилось: ") + string.Join("; ", errors)).Trim();
            if (text.Length > 0) Say(text + note);
        }

        /// <summary>Какой кнопкой поставить эти библиотеки.</summary>
        private static string Buttons(List<string> missing)
        {
            var known = missing.Count(n => LibrarySetup.Find(n) != null);
            string auto = L.T("«Установить библиотеки»"), own = L.T("«Добавить библиотеку»");
            return known == missing.Count ? auto : known == 0 ? own : auto + L.T(", а остальные добавьте кнопкой ") + own;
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
                    Say(L.T("Получаю список библиотек..."));
                    var names = wanted.Concat(plan.SelectMany(r => r.Needs)).ToList();
                    set = await Task.Run(async () => ModSet.MissingLibraries(await ModSet.ListAsync(project), game, names));
                }
                var size = set.Sum(f => f.Size) + plan.Where(r => r.Files != null).Sum(r => r.Files.Sum(f => f.Size));
                var list = string.Join("\n", plan.Select(r => "• " + (r.Files != null ? r.Title + ", " + r.Site : r.Title + L.T(", с сервера ") + project.Title + ": " + string.Join(", ", wanted.Where(n => LibrarySetup.Find(n) == r)))));
                if (!Confirm(L.T("Скачать и установить библиотеки?\n\n") + list + L.T("\n\nРазмер: ") + (size + 99999) / 100000 / 10.0 + L.T(" МБ. Файлы, которые уже есть, не изменятся. Библиотеки получают доступ к игре и вашему паролю.")))
                {
                    button.IsEnabled = true;
                    Say(L.T("Библиотеки не менялись."));
                    return;
                }
            }
            catch (Exception e)
            {
                button.IsEnabled = true;
                Say(L.T("Не удалось получить список библиотек: ") + MainView.Reason(e) + ".");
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
                    Say(L.T("Скачиваю ") + release.Title + "...");
                    try
                    {
                        if (release.Files == null)
                        {
                            await Task.Run(() => ModSet.InstallAsync(project, set, game, store, Progress(L.T("Скачиваю библиотеки: "))));
                            added.Add(release.Title);
                            continue;
                        }
                        var target = Path.Combine(temp, i.ToString());
                        var path = await Task.Run(() => LibrarySetup.DownloadAsync(release, target));
                        var done = LibrarySetup.Install(release, path, folder,
                            names => Confirm(L.T("Уже есть, но с другими файлами: ") + names + L.T(". Заменить? Прежние файлы уйдут в корзину.")), Mods.Recycle);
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
            Say(((added.Count > 0 ? L.T("Установлено: ") + string.Join(", ", added) + "." + WhenApplied() : L.T("Библиотеки не менялись.")) +
                (errors.Count > 0 ? L.T(" Не получилось: ") + string.Join("; ", errors) + "." : "")).Trim());
        }

        private async Task GetMoonLoaderAsync()
        {
            if (!Confirm(L.T("Установить MoonLoader с библиотеками?\n\nЭто сторонняя программа. Лаунчер скачает тот же набор, что и официальный, с сервера ") + project.Title + L.T(", около 30 МБ. Скрипты для неё получают доступ к игре и вашему паролю."))) return;
            var button = Get<Button>("GetMoonLoader");
            button.IsEnabled = false;
            Say(L.T("Скачиваю MoonLoader..."));
            try
            {
                var note = await MainView.SetUpMoonLoaderAsync(project, game, store, Progress(L.T("Скачиваю MoonLoader: ")));
                downloading = false;
                Refresh();
                Say(L.T("MoonLoader установлен.") + note + WhenApplied());
            }
            catch (Exception e) { downloading = false; Say(L.T("Не удалось установить MoonLoader: ") + MainView.Reason(e) + "."); }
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
            catch (Exception e) { Say(L.T("Не удалось открыть папку: ") + e.Message); }
        }

        private void Say(string text) { status.Text = text; }
    }
}
