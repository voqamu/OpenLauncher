// Окно лаунчера. Разметка лежит в MainWindow.xaml, логика в Core.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

[assembly: AssemblyTitle("Open Launcher")]
[assembly: AssemblyProduct("Open Launcher")]
[assembly: AssemblyDescription("Неофициальный лаунчер Arizona RP и Rodina RP с открытым кодом")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)] // системные DLL берём только из папки Windows

namespace OpenLauncher
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            SystemDlls.OnlyFromWindows();
            var folder = AppDomain.CurrentDomain.BaseDirectory;
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var error = e.ExceptionObject as Exception;
                if (error == null) return;
                var saved = LauncherLog.Write(folder, Assembly.GetExecutingAssembly().GetName().Version, error, DateTime.Now);
                MessageBox.Show("Лаунчер закрывается из-за ошибки: " + error.GetBaseException().Message + (saved ? "\n\nПодробности записаны в " + LauncherLog.FileName + " рядом с лаунчером. Их можно приложить к сообщению об ошибке, личных данных там нет." : ""),
                    "Open Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            };
            if (args.Length > 0 && args[0] == QuickStart.Flag)
            {
                // Окна лаунчера здесь нет, поэтому вопросы сами загружают оформление.
                Func<ResourceDictionary> look = () =>
                {
                    var s = Settings.Load(Path.Combine(folder, "settings.json"));
                    return LookView.LoadTheme(Palettes.Compute(s.Palette, s.LightLook, DateTime.Now.TimeOfDay.TotalHours, s.Accent, null));
                };
                QuickStart.Play(args, folder, Portable.RegisteredDocuments(), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    text => AskView.Ask(null, look(), text, false),
                    text => AskView.Tell(null, look(), text));
                return;
            }
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var view = Show(app, folder);
            view.Window.ContentRendered += (s, e) =>
            {
                SelfUpdate.TellOpened(args);
                var exe = Assembly.GetExecutingAssembly().Location;
                Task.Run(() => SelfUpdate.CleanUpAsync(exe, args.Length > 0 && args[0] == SelfUpdate.Flag ? 60 : 1));
            };
            app.Run();
            MainView.Restoring.Wait(); // окно закрыли сразу после запуска без скриптов: MoonLoader ещё нужно вернуть
            LauncherLog.Exit();
        }

        /// <summary>Открывает окно. После сброса настроек вызывается снова, чтобы собрать окно заново.</summary>
        internal static MainView Show(Application app, string folder)
        {
            var view = new MainView(folder);
            view.ResetDone += () =>
            {
                Show(app, folder); // новое окно становится главным, поэтому старое можно закрыть
                view.Window.Close();
            };
            app.MainWindow = view.Window;
            view.Window.Show();
            return view;
        }
    }

    public sealed class MainView
    {
        private const string NotChecked = "Файлы ещё не проверялись.";
        private static readonly string[] Pages = { "Servers", "Mods", "Game", "Files", "Launcher" };

        public readonly Window Window;

        /// <summary>Настройки сброшены, окно нужно открыть заново.</summary>
        public event Action ResetDone;

        /// <summary>Вопрос «да или нет». Проверки подставляют сюда готовый ответ.</summary>
        public Func<string, bool> Confirm;

        /// <summary>Показывает, что изменит сброс. null, если игрок отказался, иначе сбросить ли и настройки. Проверки подставляют готовый ответ.</summary>
        public Func<ResetPlan, bool?> AskReset;

        /// <summary>Обычные «Документы» и то, как они записаны в реестре. Проверки подставляют сюда свои.</summary>
        public string Documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), RegisteredDocuments = Portable.RegisteredDocuments();

        /// <summary>Куда класть ярлыки. Проверки подставляют свою папку, чтобы не трогать рабочий стол.</summary>
        public string ShortcutFolder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        /// <summary>Где искать новые версии лаунчера. Проверки подставляют сюда свой сервер.</summary>
        public ReleaseSource Releases = ReleaseSource.GitHub;

        private readonly string folder, settingsPath;
        private readonly Settings settings;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        private readonly DispatcherTimer keepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly KeepWindow keep = new KeepWindow();
        private List<Server> servers = new List<Server>();
        private Project project;
        private bool filling, discarded, checking, switching, installing, pinging, resetting, askingLauncher;
        private GameRun lastRun;                         // запуск, за которым лаунчер следит
        private CrashReport crash;                       // последний разобранный вылет
        private LauncherRelease release;                 // найденная новая версия лаунчера
        private volatile bool stopUpdate;
        private CheckBox graphicsBox, modernBox, particlesBox;
        private int graphicsChanges;
        private IDisposable filesLock;
        private FolderState found;                       // что нашлось на диске, null, пока идёт поиск
        private Task finding = Task.FromResult(true);    // последний начатый поиск
        private ModsView mods;                           // раздел «Моды» для нынешней папки игры, установка в нём может ещё идти
        private string signature = "";

        private readonly ListBox list;
        private readonly TextBox nick, search, gameFolder, extra;
        private readonly TextBlock extraInfo, status, filesState, updateText, preloadInfo;
        private readonly Border updateBar, launcherBar, crashBar, nickError;
        private readonly LookView look;
        private readonly DispatcherTimer motionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private bool gameRunning;
        private readonly WrapPanel savedNicks;
        private readonly Button play, checkFiles;

        public MainView(string launcherFolder)
        {
            folder = launcherFolder;
            settingsPath = Path.Combine(folder, "settings.json");
            settings = Settings.Load(settingsPath);
            project = Project.ById(settings.Project);

            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Resources = LookView.LoadTheme(Palettes.Compute(settings.Palette, settings.LightLook, DateTime.Now.TimeOfDay.TotalHours, settings.Accent, null));
            look = new LookView(Window.Resources, Get<Border>("Side"), Get<Grid>("SideArt"));

            list = Get<ListBox>("Servers");
            nick = Get<TextBox>("Nick");
            search = Get<TextBox>("Search");
            gameFolder = Get<TextBox>("Folder");
            status = Get<TextBlock>("Status");
            nickError = Get<Border>("NickError");
            savedNicks = Get<WrapPanel>("SavedNicks");
            filesState = Get<TextBlock>("FilesState");
            filesState.Text = NotChecked;
            updateText = Get<TextBlock>("UpdateText");
            updateBar = Get<Border>("UpdateBar");
            launcherBar = Get<Border>("LauncherBar");
            crashBar = Get<Border>("CrashBar");
            preloadInfo = Get<TextBlock>("PreloadInfo");
            extra = Get<TextBox>("ExtraArguments");
            extraInfo = Get<TextBlock>("ExtraInfo");
            play = Get<Button>("Play");
            modernBox = Get<CheckBox>("ModernCore");
            checkFiles = Get<Button>("CheckFiles");

            Confirm = text => AskView.Ask(Window, Window.Resources, text, true);

            AskReset = plan =>
            {
                var view = new ResetView(project, plan, Portable.IsBeside(plan.Game, folder), Window);
                view.Window.SourceInitialized += (s, e) => LookView.TitleBar(view.Window);
                return view.Ask();
            };

            BuildControls();
            WireEvents();
            ShowNicks();
            ShowFolder(); // пока «Ищу игру...», сам поиск начнётся, когда окно появится
            ShowPlayText();
        }

        private T Get<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        private void BuildControls()
        {
            foreach (var p in Project.All)
            {
                var item = p;
                var r = new RadioButton { Content = p.Title, GroupName = "project", IsChecked = p == project };
                r.Checked += async (s, e) =>
                {
                    project = item;
                    settings.Project = item.Id;
                    Save();
                    servers = new List<Server>();
                    ShowServers();
                    FindFolder(true);
                    updateBar.Visibility = Visibility.Collapsed;
                    filesState.Text = NotChecked;
                    ShowParticles();
                    await LoadServersAsync();
                    await FolderReadyAsync();
                    if (settings.CheckUpdates) await CheckFilesAsync(false);
                };
                Get<StackPanel>("Projects").Children.Add(r);
            }

            foreach (var m in Launch.MemoryChoices)
            {
                var value = m;
                var r = new RadioButton { Content = m == 0 ? "Не задавать" : m.ToString(), GroupName = "memory", IsChecked = m == settings.Memory, Margin = new Thickness(0, 0, 6, 6) };
                r.Checked += (s, e) => { settings.Memory = value; Save(); };
                Get<WrapPanel>("Memory").Children.Add(r);
            }

            foreach (var o in GameOption.All)
            {
                var option = o;
                var c = new CheckBox { Content = o.Title, ToolTip = o.Hint + "\nПараметр: " + o.Flag, IsChecked = settings.IsOn(o) };
                RoutedEventHandler changed = (s, e) => { settings.Options[option.Flag] = c.IsChecked == true; Save(); };
                if (option.Flag == Graphics.Flag)
                {
                    graphicsBox = c;
                    changed = async (s, e) => { if (!switching) await ChangeGraphicsAsync(c.IsChecked == true); };
                }
                c.Checked += changed;
                c.Unchecked += changed;
                Get<Panel>("Options").Children.Add(c);
                if (option.Flag == Graphics.Flag) AddParticlesBox();
            }

            for (var i = 0; i < Cdn.Kinds.Length; i++)
            {
                var index = i;
                var c = new CheckBox { Content = Cdn.Kinds[i], IsChecked = settings.ReserveCdn[i] };
                AutomationName(c, "Резервный CDN: " + Cdn.Kinds[i]);
                RoutedEventHandler changed = (s, e) => { settings.ReserveCdn[index] = c.IsChecked == true; Save(); };
                c.Checked += changed;
                c.Unchecked += changed;
                Get<Panel>("CdnKinds").Children.Add(c);
            }

            for (var i = 0; i < Palettes.All.Length; i++)
            {
                var id = Palettes.All[i];
                var r = new RadioButton { Content = Palettes.Titles[i], ToolTip = Palettes.Hints[i], Tag = id, IsChecked = settings.Palette == id, Background = LookView.Preview(id, settings.Accent) };
                r.SetResourceReference(FrameworkElement.StyleProperty, "Swatch");
                r.Checked += (s, e) => { settings.Palette = id; ChangeLook(); };
                Get<Panel>("PaletteChoices").Children.Add(r);
            }
            Get<RadioButton>(settings.LightLook ? "LightLook" : "DarkLook").IsChecked = true;
            Get<RadioButton>("LightLook").Checked += (s, e) => { settings.LightLook = true; ChangeLook(); };
            Get<RadioButton>("DarkLook").Checked += (s, e) => { settings.LightLook = false; ChangeLook(); };

            foreach (var a in Palettes.Accents)
            {
                var color = a;
                var b = new Button { Width = 28, Height = 28, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0), ToolTip = "Свой цвет", Background = Brush(a) };
                AutomationName(b, "Свой цвет " + a);
                b.Click += (s, e) =>
                {
                    settings.Accent = color;
                    var own = Get<Panel>("PaletteChoices").Children.OfType<RadioButton>().First(r => (string)r.Tag == Palettes.Own);
                    own.Background = LookView.Preview(Palettes.Own, color);
                    if (own.IsChecked == true) ChangeLook(); else own.IsChecked = true;
                };
                Get<StackPanel>("Accents").Children.Add(b);
            }
        }

        private void WireEvents()
        {
            nick.Text = settings.Nick;
            nick.TextChanged += (s, e) =>
            {
                settings.Nick = nick.Text.Trim();
                nickError.Visibility = settings.Nick.Length == 0 || Launch.IsValidNick(settings.Nick) ? Visibility.Collapsed : Visibility.Visible;
            };
            nick.LostKeyboardFocus += (s, e) => Save();
            extra.MaxLength = ExtraArguments.MaxLength;
            extra.Text = settings.ExtraArguments;
            ShowExtra();
            extra.TextChanged += (s, e) => { settings.ExtraArguments = extra.Text.Trim(); ShowExtra(); };
            extra.LostKeyboardFocus += (s, e) => Save();
            search.TextChanged += (s, e) =>
            {
                Get<TextBlock>("SearchHint").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                ShowServers();
            };

            list.SelectionChanged += (s, e) =>
            {
                var server = list.SelectedItem as Server;
                if (filling || server == null) return;
                settings.LastServer[project.Id] = server.Number;
                Save();
                ShowPlayText();
            };
            list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                if (b != null && b.Tag is Server) ToggleFavorite((Server)b.Tag);
            }));
            list.MouseDoubleClick += (s, e) =>
            {
                var source = e.OriginalSource as FrameworkElement;
                if (source != null && source.DataContext is Server && !IsInsideButton(source)) Play();
            };

            var cdnKinds = Get<Panel>("CdnKinds");
            cdnKinds.IsEnabled = !settings.OmitCdn;
            Bind("OmitCdn", settings.OmitCdn, on => { settings.OmitCdn = on; cdnKinds.IsEnabled = !on; });
            Bind("CheckUpdates", settings.CheckUpdates, on => settings.CheckUpdates = on);
            Bind("PreloadDlls", settings.PreloadDlls, on => { settings.PreloadDlls = on; ShowPreload(); FindFolder(false); });
            Window.Activated += (s, e) => { if (Window.IsLoaded && finding.IsCompleted) FindFolder(false); ShowLook(); ShowParticles(); }; // пока окно было не активно, файлы в папке могли измениться
            RoutedEventHandler modernChanged = async (s, e) => { if (!switching) await ChangeModernCoreAsync(modernBox.IsChecked == true); };
            modernBox.Checked += modernChanged;
            modernBox.Unchecked += modernChanged;
            // Одна и та же галочка в двух местах: у нижней кнопки «Скачать игру» и в «Портативном режиме».
            Bind("WithMoonLoader", settings.WithMoonLoader, on => { settings.WithMoonLoader = on; Get<CheckBox>("WithMoonLoaderNow").IsChecked = on; });
            Bind("WithMoonLoaderNow", settings.WithMoonLoader, on => { settings.WithMoonLoader = on; Get<CheckBox>("WithMoonLoader").IsChecked = on; });
            Bind("CloseAfterStart", settings.CloseAfterStart, on => settings.CloseAfterStart = on);

            Bind("KeepWindow", settings.KeepWindow, on =>
            {
                settings.KeepWindow = on;
                keep.Forget();
                keepTimer.IsEnabled = on;
            });
            keepTimer.Tick += (s, e) =>
            {
                if (keep.Check(DateTime.UtcNow)) Say("Игра несколько раз подряд свернулась, попробую вернуть её снова через " + (int)KeepWindow.PauseTime.TotalSeconds + " секунд.");
            };

            Get<Button>("Refresh").Click += async (s, e) => await LoadServersAsync();
            foreach (var page in Pages)
            {
                var name = page;
                Get<RadioButton>("Nav" + page).Checked += (s, e) => ShowPage(name);
            }
            foreach (var name in new[] { "Browse", "BrowseNow" }) Get<Button>(name).Click += (s, e) => BrowseFolder();
            Bind("Animation", settings.Animation, on => { settings.Animation = on; ShowMotion(); });
            Get<Button>("ChooseLook").Click += (s, e) => { settings.LookChosen = true; Save(); ShowUpdateButtons(); GoTo("Launcher"); };
            Get<Button>("HideLook").Click += (s, e) => { settings.LookChosen = true; Save(); ShowUpdateButtons(); };
            Get<Button>("MakeShortcut").Click += (s, e) => MakeShortcut();
            Get<Button>("CopyCommand").Click += (s, e) => CopyCommand();
            Get<Button>("ResetSettings").Click += (s, e) =>
            {
                if (AskView.Ask(Window, Window.Resources, "Удалить ники, избранное и все настройки лаунчера?\n\nИгру это не затронет.", false)) Reset();
            };
            checkFiles.Click += async (s, e) => await CheckFilesAsync(true);
            foreach (var name in new[] { "UpdateGame", "UpdateNow" }) Get<Button>(name).Click += async (s, e) => await UpdateGameAsync(false);
            Get<Button>("RepairGame").Click += async (s, e) => await UpdateGameAsync(true);
            Get<Button>("ResetGame").Click += async (s, e) => await ResetGameAsync();
            Get<Button>("StopUpdate").Click += (s, e) => { stopUpdate = true; Say("Останавливаю..."); };
            Get<Button>("HideUpdate").Click += (s, e) => HideUpdate();
            Get<TextBlock>("LauncherVersion").Text = "Версия " + LauncherVersion;
            Get<Button>("CheckLauncher").Click += async (s, e) => await CheckLauncherAsync(true);
            Get<Button>("UpdateLauncher").Click += async (s, e) => await UpdateLauncherAsync();
            Get<Button>("LauncherNews").Click += (s, e) => OpenReleasePage();
            Get<Button>("HideLauncher").Click += (s, e) => { settings.HiddenLauncher = release.Version.ToString(); Save(); launcherBar.Visibility = Visibility.Collapsed; };
            foreach (var name in new[] { "InstallGame", "InstallNow" }) Get<Button>(name).Click += async (s, e) => await InstallGameAsync();
            play.Click += (s, e) => Play();
            Get<Button>("CrashDetails").Click += (s, e) => ShowCrashDetails();
            Get<Button>("CrashNoScripts").Click += (s, e) => PlayWithoutScripts();
            Get<Button>("CrashRestore").Click += (s, e) => RestoreAfterCrash();
            Get<Button>("HideCrash").Click += (s, e) => crashBar.Visibility = Visibility.Collapsed;

            timer.Tick += async (s, e) => { if (Window.WindowState != WindowState.Minimized) await LoadServersAsync(); };
            motionTimer.Tick += async (s, e) =>
            {
                if (Window.WindowState == WindowState.Minimized) return;
                ShowPayDay();
                gameRunning = await Task.Run(() => Launch.IsGameRunning());
                ShowMotion();
            };
            Window.StateChanged += (s, e) => ShowMotion();
            Window.SourceInitialized += (s, e) => LookView.TitleBar(Window);
            Window.Loaded += async (s, e) => { timer.Start(); motionTimer.Start(); ShowMotion(); keepTimer.IsEnabled = settings.KeepWindow; FindFolder(true); ContinueLastRun(); if (settings.CheckUpdates) { var ignored = CheckLauncherAsync(false); } await LoadServersAsync(); await FolderReadyAsync(); if (settings.CheckUpdates) await CheckFilesAsync(false); };
            Window.Closing += (s, e) => { if (installing) { e.Cancel = true; Say("Подождите, обновление устанавливается."); } };
            Window.Closing += (s, e) => { if (e.Cancel) return; stopUpdate = true; timer.Stop(); motionTimer.Stop(); keepTimer.Stop(); Save(); };
        }

        /// <summary>Подсказка под полем своих параметров: ошибка, предупреждение или обычное пояснение.</summary>
        private void ShowExtra()
        {
            var error = ExtraArguments.Error(settings.ExtraArguments);
            var warning = error == null ? ExtraArguments.Warning(settings.ExtraArguments) : null;
            extraInfo.Text = error != null ? "Ошибка: " + error + "."
                : warning != null ? "Осторожно: " + warning + "."
                : "Через пробел, например --arz-renderer=auto. Незнакомый игре параметр может сбить и остальные.";
            extraInfo.Foreground = error != null || warning != null ? Brush("#FFB4A8") : (Brush)Window.FindResource("Muted");
        }

        /// <summary>Это настройка самой игры, а не параметр запуска, поэтому её нет в GameOption. См. Particles.cs.</summary>
        private void AddParticlesBox()
        {
            particlesBox = new CheckBox
            {
                Content = "Старые частицы",
                ToolTip = "Кровь, искры, дым и гильзы как до Arizona Future.\nВключает в игре «Эффекты частиц: Классические», а старую гильзу берёт из файлов самой игры"
            };
            // Click, а не Checked: когда галочку меняет ShowParticles, писать ничего не нужно.
            // Гильза меняется перед запуском игры, см. GameStart.Run: тогда учтётся и выбор, сделанный в самой игре.
            particlesBox.Click += (s, e) =>
            {
                var old = particlesBox.IsChecked == true;
                if (Particles.TrySet(old)) Say((old ? "Старые" : "Новые") + " частицы включены. " + (Launch.IsGameRunning() ? "Перезапустите игру, чтобы их увидеть." : "Вы увидите их, когда запустите игру."));
                else Say("Не удалось сохранить выбор частиц. Поменяйте его в настройках игры: «Эффекты частиц».");
                ShowParticles();
            };
            Get<Panel>("Options").Children.Add(particlesBox);
            ShowParticles();
        }

        /// <summary>Показывает то, что сейчас выбрано в игре.</summary>
        private void ShowParticles()
        {
            particlesBox.IsEnabled = Particles.IsFor(project);
            particlesBox.IsChecked = particlesBox.IsEnabled && Particles.AreOld();
        }

        /// <summary>Связывает переключатель с настройкой.</summary>
        private void Bind(string name, bool value, Action<bool> set)
        {
            var box = Get<CheckBox>(name);
            box.IsChecked = value;
            RoutedEventHandler changed = (s, e) => { set(box.IsChecked == true); Save(); };
            box.Checked += changed;
            box.Unchecked += changed;
        }

        // ---------- Разделы и оформление ----------

        private void GoTo(string page) { Get<RadioButton>("Nav" + page).IsChecked = true; }

        private void ShowPage(string page)
        {
            foreach (var p in Pages) Get<FrameworkElement>("Page" + p).Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
            if (page == "Mods") ShowMods();
            if (!settings.Animation || !LookView.CanMove) return;
            var shown = Get<FrameworkElement>("Page" + page);
            var time = TimeSpan.FromMilliseconds(160);
            var shift = new TranslateTransform();
            shown.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, time));
            shown.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, time) { FillBehavior = FillBehavior.Stop });
        }

        private void ChangeLook()
        {
            settings.LookChosen = true;
            Save();
            ShowUpdateButtons();
            ShowLook();
        }

        /// <summary>Красит окно под палитру, выбранный сервер и время.</summary>
        private void ShowLook()
        {
            var server = list.SelectedItem as Server;
            var hour = DateTime.Now.TimeOfDay.TotalHours;
            var colors = Palettes.Compute(settings.Palette, settings.LightLook, hour, settings.Accent, server);
            look.Show(colors, hour, Palettes.Fullness(server), project.Id == "rodina", settings.Animation && LookView.CanMove && Window.IsLoaded);
            foreach (var s in servers) s.SetBarFill(look.BarFor(s));
            LookView.TitleBar(Window);
        }

        /// <summary>Картинка движется, только когда на неё можно смотреть и она никому не мешает.</summary>
        private void ShowMotion()
        {
            look.Move(settings.Animation && LookView.CanMove && Window.WindowState != WindowState.Minimized && !gameRunning);
        }

        // ---------- Серверы ----------

        public async Task LoadServersAsync()
        {
            var current = project;
            var cache = Path.Combine(folder, "servers-" + current.Id + ".json");
            try
            {
                var json = await ServerList.LoadAsync(current, Net.GetAsync);
                var fresh = ServerList.Parse(json, current.Id);
                if (current != project) return; // пока грузили, выбрали другой проект
                foreach (var s in fresh) s.CopyPing(servers.FirstOrDefault(x => x.Host == s.Host));
                servers = fresh;
                ShowServers();
                Say("Онлайн обновлён в " + DateTime.Now.ToString("HH:mm") + ". Всего игроков: " + servers.Sum(x => x.Online).ToString("N0"));
                try { File.WriteAllText(cache, json); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            catch (Exception e)
            {
                if (current != project) return;
                if (servers.Count == 0 && File.Exists(cache))
                {
                    try { servers = ServerList.Parse(File.ReadAllText(cache), current.Id); ShowServers(); }
                    catch (Exception) { /* сохранённый список испорчен, остаёмся без него */ }
                }
                // Список прошлый, акция могла уже закончиться.
                if (servers.Any(s => s.Experience > 0)) { foreach (var s in servers) s.Experience = 0; ShowServers(); }
                var reason = e is TaskCanceledException ? "сервер не ответил за 15 секунд" : e.GetBaseException().Message;
                Say("Не удалось обновить онлайн: " + reason + (servers.Count > 0 ? ". Показан прошлый список." : ""));
            }
            var ignored = MeasurePingsAsync(); // пинг появится сам, ждать его незачем
        }

        private void ShowPayDay() { Get<TextBlock>("PayDay").Text = PayDay.Text(project, DateTime.UtcNow); }

        private async Task MeasurePingsAsync()
        {
            if (pinging) return;
            pinging = true;
            try
            {
                List<Server> measured;
                do
                {
                    measured = servers;
                    await ServerPing.MeasureAllAsync(measured);
                }
                while (measured != servers); // пока измеряли, список сменился, например выбрали другой проект
            }
            finally { pinging = false; }
        }

        private void ShowServers()
        {
            int last;
            settings.LastServer.TryGetValue(project.Id, out last);
            ShowPayDay();
            foreach (var s in servers) s.Favorite = settings.Favorites.Contains(Key(s));
            var text = search.Text.Trim();
            var shown = servers
                .Where(s => text.Length == 0 || s.Name.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0 || s.Number.ToString() == text)
                .OrderByDescending(s => s.Favorite).ThenBy(s => s.Number).ToList();

            filling = true;
            list.ItemsSource = shown;
            list.SelectedItem = shown.FirstOrDefault(s => s.Number == last);
            filling = false;
            ShowPlayText();
        }

        private string Key(Server s) { return project.Id + ":" + s.Number; }

        private void ToggleFavorite(Server s)
        {
            if (!settings.Favorites.Remove(Key(s))) settings.Favorites.Add(Key(s));
            Save();
            ShowServers();
        }

        private void ShowPlayText()
        {
            var s = list.SelectedItem as Server;
            play.Content = s == null ? "Выберите сервер" : "Играть на " + s.Name;
            Get<TextBlock>("ChosenNumber").Text = s == null ? "Сервер не выбран" : project.Title + ", сервер " + s.Number;
            Get<TextBlock>("ChosenName").Text = s == null ? project.Title : s.Name;
            Get<TextBlock>("ChosenName").ToolTip = s == null ? null : s.Name;
            Get<StackPanel>("Chosen").DataContext = s;
            Get<StackPanel>("ChosenState").Visibility = s == null ? Visibility.Hidden : Visibility.Visible;
            ShowLook();
        }

        // ---------- Ники ----------

        private void ShowNicks()
        {
            savedNicks.Children.Clear();
            foreach (var n in settings.Nicks)
            {
                var value = n;
                var use = new Button { Content = n, Padding = new Thickness(9, 4, 9, 4), FontSize = 13 };
                use.SetResourceReference(FrameworkElement.StyleProperty, "Glass");
                use.Click += (s, e) => { nick.Text = value; Save(); };
                var remove = new Button { Content = "×", Padding = new Thickness(6, 4, 6, 4), FontSize = 13, ToolTip = "Убрать из списка" };
                remove.SetResourceReference(FrameworkElement.StyleProperty, "Glass");
                AutomationName(remove, "Убрать " + n);
                remove.Click += (s, e) => { settings.Nicks.Remove(value); Save(); ShowNicks(); };
                savedNicks.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 4, 4), Children = { use, remove } });
            }
        }

        private void RememberNick()
        {
            settings.Nicks.Remove(settings.Nick);
            settings.Nicks.Insert(0, settings.Nick);
            if (settings.Nicks.Count > 8) settings.Nicks.RemoveRange(8, settings.Nicks.Count - 8);
            Save();
            ShowNicks();
        }

        // ---------- Папка с игрой ----------

        /// <summary>Всё, что окну нужно знать о папке игры. Собирается в фоне: уснувший диск отвечает по несколько секунд.</summary>
        private sealed class FolderState
        {
            public string Game, DllProblem;
            public List<string> Dlls = new List<string>();
            public bool? ModernCore; // null, если узнать не удалось
            public bool MoonLoader;

            public static FolderState Read(Project project, string saved, string launcher)
            {
                var state = new FolderState { Game = GameStart.FindFolder(project, saved, launcher) };
                if (state.Game == null) return state;
                if (!NoScripts.IsPending(launcher) && !Launch.IsGameRunning()) NoScripts.RestoreLeft(state.Game);
                try { state.Dlls = Preload.Find(state.Game); }
                catch (Exception e) { state.DllProblem = e.Message; }
                state.ModernCore = HasModernCore(state.Game);
                state.MoonLoader = OpenLauncher.MoonLoader.IsInstalled(state.Game);
                return state;
            }

            public static bool? HasModernCore(string game)
            {
                try { return OpenLauncher.ModernCore.Installed(game).Count > 0; }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
            }
        }

        /// <summary>Папка игры или null, если её нет или она ещё ищется.</summary>
        private string GameFolder { get { return found == null ? null : found.Game; } }

        /// <param name="again">Искать заново: выбран другой проект или другая папка. Иначе прежний ответ действует, пока не готов новый.</param>
        private void FindFolder(bool again)
        {
            if (again)
            {
                found = null;
                ShowFolder();
            }
            finding = FindFolderAsync(project, again);
        }

        private async Task FindFolderAsync(Project current, bool again)
        {
            string saved;
            settings.GameFolders.TryGetValue(current.Id, out saved);
            var state = await Task.Run(() => FolderState.Read(current, saved, folder));
            string now;
            settings.GameFolders.TryGetValue(project.Id, out now);
            if (current != project || saved != now) return; // пока искали, выбрали другое: там свой поиск
            var moved = again || found == null || found.Game != state.Game;
            if (moved && found != null && (switching || checking)) return; // с прежней папкой как раз идёт работа, новую покажем в следующий раз
            found = state;
            if (moved) ShowFolder();
            else { ShowPreload(); ShowModernCore(); ShowUpdateButtons(); ShowMods(); }
        }

        /// <summary>Ждёт, пока закончится поиск, даже если во время него начали новый.</summary>
        private async Task FolderReadyAsync()
        {
            Task last;
            do
            {
                last = finding;
                await last;
            }
            while (last != finding);
        }

        private void ShowFolder()
        {
            var f = GameFolder;
            gameFolder.Text = f ?? (found == null ? "Ищу игру..." : "Не найдена");
            gameFolder.ToolTip = f;
            checkFiles.IsEnabled = f != null;
            ShowPreload();
            ShowModernCore();
            ShowPortable();
            ShowMods();
        }

        // ---------- Портативный режим ----------

        private void ShowUpdateButtons()
        {
            Get<Button>("UpdateGame").Visibility = Portable.IsBeside(GameFolder, folder) ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("UpdateGame").IsEnabled = Get<Button>("UpdateNow").IsEnabled = !switching;
            Get<Button>("UpdateLauncher").IsEnabled = !switching;
            Get<Button>("RepairGame").IsEnabled = Get<Button>("ResetGame").IsEnabled = !switching && GameFolder != null;

            var installable = found != null && !Portable.IsBeside(GameFolder, folder);
            Get<StackPanel>("InstallPanel").Visibility = installable ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("InstallPanel").IsEnabled = Get<Button>("InstallNow").IsEnabled = Get<CheckBox>("WithMoonLoaderNow").IsEnabled = !switching;
            Get<Border>("NoGameBar").Visibility = installable && GameFolder == null ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("NoGameText").Text = "Игра " + project.Title + " не найдена. Её можно скачать в папку лаунчера или указать готовую.";
            Get<Border>("LookBar").Visibility = !settings.LookChosen && found != null && Get<Border>("NoGameBar").Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("WithMoonLoaderText").Text = found != null && found.MoonLoader
                ? "Перенести MoonLoader со скриптами и настройками из " + GameFolder
                : "Поставить MoonLoader с библиотеками для скриптов .lua, около 30 МБ";
        }

        private void ShowPortable()
        {
            ShowUpdateButtons();
            Get<TextBlock>("PortableState").Text = found == null ? "" : Portable.IsBeside(GameFolder, folder)
                ? "Игра лежит рядом с лаунчером: эту папку можно переносить целиком. Настройки, чат-логи и скриншоты игра пишет в папку " + Portable.ProfileFolder + ", а не в «Документы»."
                : "Чтобы носить игру с собой, скачайте её сюда кнопкой ниже или скопируйте её папку " + project.Id + " в папку " + Portable.GameFolderName + " рядом с лаунчером.";
        }

        // ---------- Моды ----------

        private void OpenMods() { GoTo("Mods"); }

        /// <summary>Показывает скрипты нынешней папки игры или объясняет, почему сейчас их менять нельзя.</summary>
        private void ShowMods()
        {
            var game = GameFolder;
            var why = found == null ? "Ищу игру..."
                : game == null ? "Сначала нужна игра: скачайте её или укажите папку в разделе «Файлы игры»."
                : resetting ? "Подождите, игра сбрасывается."
                : NoScripts.IsPending(folder) ? "Игра запущена без скриптов. Подождите, пока MoonLoader вернётся на место, обычно это около минуты." : null;
            var place = Get<Border>("ModsPlace");
            place.Visibility = why == null ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("NoMods").Text = why ?? "";
            if (why != null || Get<RadioButton>("NavMods").IsChecked != true) return;
            if (mods == null || mods.Game != game) mods = new ModsView(project, game, Window, Path.Combine(folder, MoonLoader.StoreFolder), folder);
            else mods.Refresh();
            place.Child = mods.View;
        }

        // ---------- Свои DLL ----------

        private void ShowPreload()
        {
            Get<Border>("PreloadNote").Visibility = settings.PreloadDlls ? Visibility.Visible : Visibility.Collapsed; // видно из любого раздела
            preloadInfo.Visibility = settings.PreloadDlls ? Visibility.Visible : Visibility.Collapsed;
            if (!settings.PreloadDlls) return;
            preloadInfo.Text = found == null ? "Ищу игру..."
                : found.DllProblem != null ? "Не удалось прочитать " + Preload.FolderName + ": " + found.DllProblem
                : found.Dlls.Count == 0 ? "Загружать нечего: в папке игры нет " + Preload.FolderName + " с файлами .dll."
                : "Загрузятся: " + string.Join(", ", found.Dlls.Select(Path.GetFileName)) + ". Они получат доступ к игре, вашим файлам и паролям. Загружайте только то, чему доверяете.";
        }

        private void BrowseFolder()
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Укажите " + Launch.GameExe + " проекта " + project.Title,
                Filter = Launch.GameExe + "|" + Launch.GameExe,
                InitialDirectory = GameFolder ?? ""
            };
            if (d.ShowDialog(Window) != true) return;
            settings.GameFolders[project.Id] = Portable.ToSaved(Path.GetDirectoryName(d.FileName), folder);
            Save();
            FindFolder(true);
        }

        /// <summary>Сверяет файлы с официальным списком. При запуске лаунчера вызывается сама, если это не выключено.</summary>
        private async Task CheckFilesAsync(bool manual)
        {
            var current = project;
            var game = GameFolder;
            if (checking || switching || game == null) return;
            checking = true;
            checkFiles.IsEnabled = false;
            updateBar.Visibility = Visibility.Collapsed;
            filesState.Text = "Проверяю файлы игры...";
            try
            {
                var json = await Net.GetAsync(current.FilesUrl);
                var changes = graphicsChanges;
                string installed = null;
                UpdatePlan plan = null;
                var r = await Task.Run(() =>
                {
                    installed = Graphics.Installed(Graphics.Parse(json), game);
                    FileReport report = null;
                    if (Portable.IsBeside(game, folder)) plan = PlanUpdate(current, game, json, installed);
                    else report = FileCheck.Compare(json, game);
                    FileList.Save(json, FileList.SavedPath(folder, current)); // пригодится для смены графики без интернета
                    return report;
                });
                if (current == project && plan != null) ShowPlan(plan, manual);
                else if (current == project) ShowReport(r, manual);
                // Если графику успели сменить во время сверки, результат уже устарел.
                if (current == project && !switching && changes == graphicsChanges && installed != null) ShowGraphics(installed == Graphics.New);
            }
            catch (Exception e)
            {
                if (current == project) filesState.Text = "Проверить файлы не удалось: " + e.GetBaseException().Message;
            }
            finally
            {
                checking = false;
                checkFiles.IsEnabled = GameFolder != null;
            }
            // Пока шла проверка, выбрали другой проект: проверяем и его.
            if (current == project || !settings.CheckUpdates) return;
            await FolderReadyAsync();
            await CheckFilesAsync(false);
        }

        private void ShowReport(FileReport r, bool manual)
        {
            if (r.Ok)
            {
                filesState.Text = "Игра обновлена: все файлы (" + r.Checked + ") совпадают с официальными.";
                return;
            }
            var all = r.Changed.Concat(r.Missing).ToList();
            Get<Button>("UpdateNow").Visibility = Visibility.Collapsed; // эту копию обновляет официальный лаунчер
            filesState.Text = "Отличается файлов: " + r.Changed.Count + ", отсутствует: " + r.Missing.Count + ".";
            signature = r.Signature;
            string hidden;
            if (!manual && settings.HiddenUpdates.TryGetValue(project.Id, out hidden) && hidden == signature) return;
            updateText.Text = "Похоже, вышло обновление игры. Не совпадают файлы: " + string.Join(", ", all.Take(3)) +
                (all.Count > 3 ? " и ещё " + (all.Count - 3) : "") +
                ". Обновите игру в официальном лаунчере, иначе сервер может не пустить. Если это ваши моды, нажмите «Скрыть».";
            updateBar.Visibility = Visibility.Visible;
        }

        // ---------- Обновление портативной игры ----------

        /// <summary>Сверяет портативную игру со списком и запоминает совпавшие файлы.</summary>
        /// <param name="full">Полная сверка для починки и сброса или null.</param>
        private UpdatePlan PlanUpdate(Project current, string game, string json, string graphics, FullCheck full = null)
        {
            var tag = graphics ?? (settings.IsOn(GameOption.All.First(o => o.Flag == Graphics.Flag)) ? Graphics.New : Graphics.Old);
            var path = GameUpdate.InstalledPath(folder, current);
            // В installed-*.json записаны файлы только той игры, что лежит рядом с лаунчером. Новая установка идёт туда же.
            var own = Portable.IsBeside(game, folder);
            var known = own ? GameUpdate.LoadInstalled(path) : new Dictionary<string, string>();
            var plan = GameUpdate.Check(GameUpdate.Parse(json, tag), game, known, full);
            if (own) GameUpdate.SaveInstalled(path, known);
            return plan;
        }

        /// <summary>Возвращает на место файлы, если прошлую установку прервали, например выключили компьютер.</summary>
        private void Recover(Project current, string game, string json, string graphics, string backup)
        {
            var known = Portable.IsBeside(game, folder) ? GameUpdate.LoadInstalled(GameUpdate.InstalledPath(folder, current)) : new Dictionary<string, string>();
            GameUpdate.Recover(GameUpdate.Parse(json, graphics ?? Graphics.Old), game, backup, known);
        }

        /// <summary>Полная сверка читает все файлы игры, поэтому показывает ход и останавливается кнопкой.</summary>
        private FullCheck ShowFullCheck(bool withDisabled)
        {
            var shown = -1L;
            return new FullCheck
            {
                WithDisabled = withDisabled,
                Progress = (done, all) =>
                {
                    if (stopUpdate) throw new OperationCanceledException();
                    var percent = all == 0 ? 0 : done * 100 / all;
                    if (percent == shown) return;
                    shown = percent;
                    Window.Dispatcher.BeginInvoke(new Action(() => { if (switching && !stopUpdate && !installing) Say("Проверяю все файлы игры: " + percent + "%"); }));
                }
            };
        }

        /// <summary>Новая папка для копий.</summary>
        private string NewBackup()
        {
            var path = Path.Combine(folder, GameUpdate.BackupFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var free = path;
            for (var i = 2; Directory.Exists(free); i++) free = path + "-" + i;
            return free;
        }

        /// <summary>Ставит скачанное и запоминает, какие файлы теперь стоят.</summary>
        private void Install(Project current, string game, Action<Dictionary<string, string>> install)
        {
            var own = Portable.IsBeside(game, folder);
            var path = GameUpdate.InstalledPath(folder, current);
            var known = own ? GameUpdate.LoadInstalled(path) : new Dictionary<string, string>();
            install(known);
            if (own) GameUpdate.SaveInstalled(path, known);
        }

        private void ShowPlan(UpdatePlan plan, bool manual)
        {
            var kept = plan.Kept.Count == 0 ? "" : " Ваши изменённые настройки (" + plan.Kept.Count + ") не трогаю: " + Names(plan.Kept) + ".";
            if (plan.Download.Count == 0)
            {
                filesState.Text = "Портативная игра обновлена, проверено файлов: " + plan.Checked + "." + kept;
                return;
            }
            filesState.Text = "Нужно обновить файлов: " + plan.Download.Count + "." + kept;
            signature = plan.Signature;
            string hidden;
            if (!manual && settings.HiddenUpdates.TryGetValue(project.Id, out hidden) && hidden == signature) return;
            updateText.Text = "Есть обновление портативной игры: файлов " + plan.Download.Count + ", " + Megabytes(plan.Size) + " МБ. Без него сервер может не пустить. Не совпадают: " + Names(plan.Download.Select(f => f.Target)) + ".";
            Get<Button>("UpdateNow").Visibility = Visibility.Visible;
            updateBar.Visibility = Visibility.Visible;
        }

        private static string Names(IEnumerable<string> files)
        {
            var all = files.ToList();
            return string.Join(", ", all.Take(3)) + (all.Count > 3 ? " и ещё " + (all.Count - 3) : "");
        }

        /// <param name="repair">
        /// «Починить игру»: читает содержимое всех файлов, а не только размер и время, и работает с любой папкой игры.
        /// Иначе «Обновить игру», только для игры рядом с лаунчером.
        /// </param>
        private async Task UpdateGameAsync(bool repair)
        {
            if (switching) return;
            if (checking) { Say("Подождите, идёт проверка файлов."); return; }
            var current = project;
            var game = GameFolder;
            var beside = Portable.IsBeside(game, folder);
            if (game == null || (!repair && !beside)) return;
            var stage = Path.Combine(folder, GameUpdate.StageFolder, current.Id);
            var backup = NewBackup();
            Busy(true);
            stopUpdate = false;
            try
            {
                Say("Сверяю файлы игры...");
                var json = await Net.GetAsync(current.FilesUrl);
                var running = Launch.IsGameRunning();
                if (repair) Get<Button>("StopUpdate").Visibility = Visibility.Visible;
                var plan = await Task.Run(() =>
                {
                    var graphics = Graphics.Installed(Graphics.Parse(json), game);
                    if (!running) Recover(current, game, json, graphics, backup);
                    var p = PlanUpdate(current, game, json, graphics, repair ? ShowFullCheck(false) : null);
                    if (repair) GameReset.CheckLinks(game, p.Download.Select(f => f.Target));
                    return p;
                });
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                if (current == project && !repair) ShowPlan(plan, true);
                var kept = plan.Kept.Count == 0 ? "" : " Изменённые настройки (" + plan.Kept.Count + ") не тронуты: " + Names(plan.Kept) + ".";
                if (plan.Download.Count == 0)
                {
                    updateBar.Visibility = Visibility.Collapsed;
                    if (repair) filesState.Text = "Все файлы игры целы, проверено: " + plan.Checked + "." + kept;
                    Say(repair ? "Чинить нечего, все файлы игры целы. Если игра всё равно не работает, дело может быть в скриптах или модах: их убирает «Сбросить игру»." : "Обновлять нечего, игра свежая.");
                    return;
                }

                var missing = await Task.Run(() => plan.Unique.Where(f => !GameUpdate.IsStaged(stage, f)).ToList());
                var size = missing.Sum(f => f.Size);
                var absent = plan.Download.Count(f => !File.Exists(Path.Combine(game, f.Target)));
                if (!Confirm((repair ? "Починить игру " + current.Title + "?\n\nПапка: " + game + (beside ? "" : "\nЭта игра лежит не в папке лаунчера, изменится именно она.") +
                        "\n\nОтличается от официальных: " + (plan.Download.Count - absent) + ", не хватает: " + absent + ". " : "Обновить портативную игру?\n\nФайлов: " + plan.Download.Count + ". ") +
                    (size > 0 ? "Скачать с сервера " + current.Title + ": " + Megabytes(size) + " МБ." : "Всё уже скачано.") +
                    "\nВаши скрипты и настройки не изменятся." +
                    (plan.Own.Count > 0 ? "\n\n" + (repair ? "Эти файлы повреждены или изменены вами: " : "Эти файлы вы, похоже, меняли сами: ") + Names(plan.Own.Select(f => f.Target)) + ". Они заменятся официальными, а копии останутся в папке " + GameUpdate.BackupFolder + "." : ""))) { Say(repair ? "Игра не менялась." : "Игра не обновлялась."); return; }
                await DownloadFilesAsync(missing, current, stage, repair ? "Скачиваю файлы: " : "Скачиваю обновление: ");
                if (Launch.IsGameRunning()) { Say(repair ? "Файлы скачаны. Закройте игру и нажмите «Починить игру» ещё раз." : "Обновление скачано. Закройте игру и нажмите «Обновить игру» ещё раз."); return; }

                stopUpdate = false;
                installing = true;
                Say(repair ? "Заменяю файлы..." : "Устанавливаю обновление...");
                await Task.Run(() => Install(current, game, installed => GameUpdate.Install(plan, game, stage, backup, installed)));
                updateBar.Visibility = Visibility.Collapsed;
                if (current == project) filesState.Text = (repair ? "Файлы игры целы" : "Портативная игра обновлена") + ", проверено файлов: " + plan.Checked + "." + (repair ? kept : "");
                Say((repair ? "Игра починена, заменено файлов: " : "Игра обновлена, файлов: ") + plan.Download.Count + "." + (plan.Own.Count > 0 ? " Копии прежних файлов лежат в папке " + GameUpdate.BackupFolder + "." : ""));
            }
            catch (Exception e)
            {
                Say(stopUpdate ? (repair ? "Починка остановлена, игра не изменилась." : "Обновление остановлено.") + " Скачанные файлы сохранены, можно продолжить позже."
                    : "Не удалось " + (repair ? "починить" : "обновить") + " игру: " + Reason(e) + ".");
            }
            finally
            {
                installing = false;
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                Busy(false);
            }
        }

        // ---------- Сброс игры ----------

        /// <summary>Возвращает чистую игру. Файлы меняются только после того, как игрок увидел весь перечень и всё скачано.</summary>
        private async Task ResetGameAsync()
        {
            if (switching) return;
            if (checking) { Say("Подождите, идёт проверка файлов."); return; }
            if (mods != null && mods.Working) { Say("Подождите, в разделе «Моды» ещё идёт установка."); return; }
            var current = project;
            var game = GameFolder;
            if (game == null || WithoutScriptsNow()) return;
            if (Launch.IsGameRunning()) { Say("Сначала закройте игру, потом нажмите «Сбросить игру»."); return; }
            var stage = Path.Combine(folder, GameUpdate.StageFolder, current.Id);
            var backup = NewBackup();
            Busy(true);
            resetting = true;
            stopUpdate = false;
            ShowMods(); // в этом разделе можно было бы менять те же файлы
            try
            {
                if (filesLock == null) throw new IOException("файлы игры сейчас меняет другая копия лаунчера");
                Say("Получаю список файлов...");
                var json = await Net.GetAsync(current.FilesUrl);
                Get<Button>("StopUpdate").Visibility = Visibility.Visible;
                var plan = await Task.Run(() =>
                {
                    var graphics = Graphics.Installed(Graphics.Parse(json), game);
                    var problem = GameReset.WhyNot(game, GameUpdate.Parse(json, graphics ?? Graphics.Old));
                    if (problem != null) throw new IOException(problem);
                    Recover(current, game, json, graphics, backup + "-recover");
                    var p = new ResetPlan { Game = game, Update = PlanUpdate(current, game, json, graphics, ShowFullCheck(true)) };
                    GameReset.Scan(p, GameUpdate.Names(json), folder, Assembly.GetExecutingAssembly().Location);
                    return p;
                });
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                if (plan.Empty) { Say("Сбрасывать нечего, игра и так чистая."); return; }

                Say("Проверьте список перед сбросом.");
                var answer = AskReset(plan);
                if (answer == null) { Say("Игра не менялась."); return; }
                var settingsToo = answer == true;
                var files = plan.Files(settingsToo);
                var remove = plan.Remove(settingsToo);
                if (files.Download.Count + remove.Count == 0) { Say("Сбрасывать нечего."); return; }

                var missing = await Task.Run(() => files.Unique.Where(f => !GameUpdate.IsStaged(stage, f)).ToList());
                await DownloadFilesAsync(missing, current, stage, "Скачиваю официальные файлы: ");
                if (Launch.IsGameRunning()) { Say("Игра запущена, сброс не начат. Закройте её и нажмите «Сбросить игру» ещё раз."); return; }
                // На другой диск файлы не переносятся, а копируются, и им нужно место.
                var size = remove.Sum(e => e.Size) + files.Own.Sum(f => new FileInfo(Path.Combine(game, f.Target)).Length);
                var free = FreeSpace(folder);
                if (!Path.GetPathRoot(Path.GetFullPath(game)).Equals(Path.GetPathRoot(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase) && free >= 0 && free < size + 200000000)
                    throw new IOException("для резервной копии на диске лаунчера нужно " + Megabytes(size + 200000000) + " МБ");

                stopUpdate = false;
                installing = true;
                Say("Сбрасываю игру...");
                await Task.Run(() => Install(current, game, installed => GameReset.Run(plan, settingsToo, stage, backup, installed)));
                updateBar.Visibility = Visibility.Collapsed;
                if (current == project) filesState.Text = "Игра сброшена, проверено файлов: " + plan.Update.Checked + ".";
                Say("Игра сброшена. Убрано файлов: " + remove.Count + ", скачано: " + files.Download.Count + "." +
                    (Directory.Exists(backup) ? " Чтобы вернуть прежние, скопируйте содержимое папки " + backup + " обратно в папку игры." : ""));
            }
            catch (Exception e)
            {
                Say(stopUpdate ? "Сброс остановлен, игра не изменилась." : "Не удалось сбросить игру: " + Reason(e) + ".");
            }
            finally
            {
                installing = false;
                resetting = false;
                ShowMods();
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                Busy(false);
            }
            FindFolder(false); // MoonLoader мог исчезнуть
        }
        /// <summary>Скачивает файлы в папку update. Кнопка «Остановить» прерывает загрузку, потом её можно продолжить.</summary>
        private async Task DownloadFilesAsync(List<GameFile> missing, Project current, string stage, string what)
        {
            var size = missing.Sum(f => f.Size);
            if (missing.Count == 0) return;
            var ready = GameUpdate.StartedSize(stage, missing);
            var free = FreeSpace(folder);
            if (free >= 0 && free < size - ready + 200000000) throw new IOException("на диске не хватает места, нужно " + Megabytes(size - ready + 200000000) + " МБ");
            Get<Button>("StopUpdate").Visibility = Visibility.Visible;
            var text = new DownloadText(size);
            await Task.Run(() => GameUpdate.DownloadAsync(missing, current.DownloadUrl, stage, n =>
            {
                if (stopUpdate) throw new OperationCanceledException();
                var state = text.Next(n);
                if (state != null) Window.Dispatcher.BeginInvoke(new Action(() => { if (switching && !stopUpdate && !installing) Say(what + state); }));
            }));
            Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
        }

        // ---------- Установка игры с нуля ----------

        /// <summary>
        /// Скачивает всю игру в папку game рядом с лаунчером. Готовую игру в другом месте не меняет.
        /// Прерванная установка продолжается: проверенные файлы заново не скачиваются.
        /// </summary>
        private async Task InstallGameAsync()
        {
            if (switching || found == null) return;
            if (checking) { Say("Подождите, идёт проверка файлов."); return; }
            var current = project;
            var other = GameFolder;
            if (Portable.IsBeside(other, folder) || WithoutScriptsNow()) return;
            var target = Path.Combine(folder, Portable.GameFolderName, current.Id);
            string stage = Path.Combine(folder, GameUpdate.StageFolder, current.Id), known = GameUpdate.InstalledPath(folder, current);
            var scripts = settings.WithMoonLoader;
            var move = MoonLoader.IsInstalled(other);
            Busy(true);
            stopUpdate = false;
            var done = false;
            try
            {
                Say("Получаю список файлов...");
                var json = await Net.GetAsync(current.FilesUrl);
                List<GameFile> missing = null;
                long ready = 0;
                var plan = await Task.Run(() =>
                {
                    var p = PlanUpdate(current, target, json, null);
                    missing = p.Unique.Where(f => !GameUpdate.IsStaged(stage, f)).ToList();
                    ready = GameUpdate.StartedSize(stage, missing);
                    return p;
                });
                if (!plan.Download.Any(f => f.Target.Equals(Launch.GameExe, StringComparison.OrdinalIgnoreCase))) throw new IOException("в списке файлов нет " + Launch.GameExe);
                var size = missing.Sum(f => f.Size) - ready;
                var problem = Portable.WhyNot(folder, RegisteredDocuments);
                if (!Confirm("Скачать игру " + current.Title + "?\n\n" + (size > 0 ? "Размер: " + Megabytes(size) + " МБ" + (size < plan.Size ? ", остальное уже скачано" : "") + ", с официального сервера проекта." : "Всё уже скачано, осталось установить.") +
                    "\nИгра встанет в папку " + target + ". Загрузку можно остановить и продолжить позже." +
                    (!scripts ? "\n\nБез MoonLoader. Если понадобятся скрипты .lua, его можно поставить позже в разделе «Моды»." : move ? "\n\nMoonLoader со скриптами и настройками будет скопирован из " + other + "." : "\n\nMoonLoader с библиотеками скачается с того же сервера, около 30 МБ. Скрипты получают доступ к игре и вашему паролю.") +
                    (other == null ? "" : "\n\nИгра в " + other + " не изменится, но лаунчер будет запускать новую.") +
                    (problem == null ? "" : "\n\nПортативный режим здесь не заработает: " + problem + "."))) { Say("Игра не скачивалась."); return; }

                await DownloadFilesAsync(missing, current, stage, "Скачиваю игру: ");
                installing = true;
                Say("Проверяю скачанное и устанавливаю игру...");
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(target);
                    var installed = GameUpdate.LoadInstalled(known);
                    GameUpdate.Install(plan, target, stage, Path.Combine(folder, GameUpdate.BackupFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss")), installed);
                    GameUpdate.SaveInstalled(known, installed);
                });
                done = true;
                settings.GameFolders[current.Id] = Portable.ToSaved(target, folder);
                Save();
                var note = "";
                if (scripts)
                    try
                    {
                        Say("Ставлю MoonLoader...");
                        if (move) await Task.Run(() => MoonLoader.CopyFrom(other, target));
                        else note = await SetUpMoonLoaderAsync(current, target, Path.Combine(folder, MoonLoader.StoreFolder),
                            state => Window.Dispatcher.BeginInvoke(new Action(() => { if (installing) Say("Скачиваю MoonLoader: " + state); })));
                        note = " MoonLoader " + (move ? "перенесён." : "установлен.") + note;
                    }
                    catch (Exception e) { note = " MoonLoader поставить не удалось: " + Reason(e) + "."; }
                Say("Игра " + current.Title + " установлена, файлов: " + plan.Download.Count + "." + note);
            }
            catch (Exception e)
            {
                Say(stopUpdate ? "Загрузка остановлена. Скачанное сохранено, нажмите «Скачать игру», чтобы продолжить." : "Не удалось установить игру: " + Reason(e) + ". Скачанное сохранено, можно продолжить.");
            }
            finally
            {
                installing = false;
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                Busy(false);
            }
            if (!done) return;
            FindFolder(true);
            await FolderReadyAsync();
        }

        /// <summary>Ставит MoonLoader. Возвращает пояснение, если набор с сервера проекта взять не удалось.</summary>
        internal static Task<string> SetUpMoonLoaderAsync(Project project, string game, string store, Action<string> progress)
        {
            return Task.Run(() => ModSet.SetUpMoonLoaderAsync(project, game, store, PluginRelease.MoonLoader, progress));
        }

        /// <summary>Свободное место на диске или -1, если узнать не удалось.</summary>
        private static long FreeSpace(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }
            catch (ArgumentException) { return -1; } // сетевая папка
            catch (IOException) { return -1; }
        }

        private void HideUpdate()
        {
            settings.HiddenUpdates[project.Id] = signature;
            Save();
            updateBar.Visibility = Visibility.Collapsed;
        }

        // ---------- Обновление лаунчера ----------

        private static readonly Version LauncherVersion = SelfUpdate.Short(Assembly.GetExecutingAssembly().GetName().Version);

        /// <summary>Ищет новую версию лаунчера. При запуске делает это молча: нет связи или выпусков, значит, и говорить не о чем.</summary>
        private async Task CheckLauncherAsync(bool manual)
        {
            if (askingLauncher) return;
            askingLauncher = true;
            Get<Button>("CheckLauncher").IsEnabled = false;
            try
            {
                if (manual) Say("Проверяю, нет ли новой версии лаунчера...");
                var source = Releases;
                var fresh = await Task.Run(() => SelfUpdate.FindAsync(source, LauncherVersion));
                if (fresh == null)
                {
                    launcherBar.Visibility = Visibility.Collapsed;
                    if (manual) Say("У вас последняя версия лаунчера, " + LauncherVersion + ".");
                    return;
                }
                release = fresh;
                if (!manual && settings.HiddenLauncher == fresh.Version.ToString()) return;
                Get<TextBlock>("LauncherText").Text = "Вышла новая версия лаунчера: " + fresh.Version + ", у вас " + LauncherVersion + ". Обновление скачается с GitHub, " +
                    (fresh.Size / 1e6).ToString("0.0") + " МБ, и лаунчер перезапустится. Игра и настройки не изменятся.";
                launcherBar.Visibility = Visibility.Visible;
                if (manual) Say("Есть новая версия лаунчера.");
            }
            catch (Exception e)
            {
                if (manual) Say("Не удалось проверить обновления лаунчера: " + (e is System.Net.Http.HttpRequestException ? "страница выпусков на GitHub недоступна" : Reason(e)) + ".");
            }
            finally
            {
                askingLauncher = false;
                Get<Button>("CheckLauncher").IsEnabled = true;
            }
        }

        /// <summary>Скачивает новую версию, запускает её и закрывает эту. Если что-то не вышло, остаётся эта.</summary>
        private async Task UpdateLauncherAsync()
        {
            if (switching || release == null || WithoutScriptsNow()) return;
            if (checking) { Say("Подождите, идёт проверка файлов."); return; }
            if (mods != null && mods.Working) { Say("Подождите, в разделе «Моды» ещё идёт установка."); return; }
            var exe = Assembly.GetExecutingAssembly().Location;
            var source = Releases;
            var fresh = release;
            var done = false;
            Busy(true);
            try
            {
                Say("Скачиваю новую версию лаунчера...");
                await Task.Run(() => SelfUpdate.CheckFolder(exe));
                if (filesLock == null) throw new IOException("файлы сейчас меняет другая копия лаунчера");
                await Task.Run(() => SelfUpdate.DownloadAsync(source, fresh, exe));
                Say("Запускаю новую версию...");
                Save();
                discarded = true; // дальше настройки ведёт новая версия
                installing = true;
                Window.IsEnabled = false;
                await Task.Run(() => SelfUpdate.Replace(exe, fresh, TimeSpan.FromMinutes(1)));
                done = true;
            }
            catch (Exception e)
            {
                discarded = false;
                Say("Не удалось обновить лаунчер: " + (e is UnauthorizedAccessException ? "нет прав на запись в папку лаунчера. Перенесите его в обычную папку или скачайте новую версию кнопкой «Что нового»" : Reason(e)) + ". Работает прежняя версия.");
            }
            finally
            {
                installing = false;
                Window.IsEnabled = true;
                Busy(false);
            }
            if (done) Window.Close();
        }

        private void OpenReleasePage()
        {
            try { using (System.Diagnostics.Process.Start(release.Page)) { } }
            catch (Exception) { Say("Не удалось открыть браузер. Страница выпуска: " + release.Page); }
        }

        // ---------- Старая и новая графика ----------

        /// <summary>Ставит переключатель как в игре: файлы могли поменять в официальном лаунчере.</summary>
        private void ShowGraphics(bool on)
        {
            if (graphicsBox.IsChecked == on) return;
            var was = switching;
            switching = true; // это не игрок нажал, менять файлы не нужно
            graphicsBox.IsChecked = on;
            switching = was;
            settings.Options[Graphics.Flag] = on;
            Save();
        }

        /// <summary>Меняет файлы и параметр запуска вместе. Если не вышло, переключатель возвращается обратно.</summary>
        private async Task ChangeGraphicsAsync(bool on)
        {
            var current = project;
            var game = GameFolder;
            var tag = on ? Graphics.New : Graphics.Old;
            var store = Path.Combine(folder, Graphics.StoreFolder);
            Busy(true);
            graphicsChanges++;
            var done = false;
            try
            {
                Say("Проверяю файлы графики...");
                var list = game == null ? null : await FileList.LoadAsync(current.FilesUrl, FileList.SavedPath(folder, current));
                var files = list == null ? new List<GraphicsFile>() : Graphics.Parse(list.Json);
                // У проекта может не быть вариантов файлов, тогда меняется только параметр запуска.
                if (files.Count > 0 && await Task.Run(() => Graphics.Installed(files, game)) != tag)
                {
                    if (Launch.IsGameRunning()) throw new IOException("сначала закройте игру");
                    var missing = await Task.Run(() => Graphics.ToDownload(files, tag, game, store));
                    var size = missing.Sum(f => f.Size);
                    if (size > 0)
                    {
                        if (list.Saved) throw new IOException("нет связи с сервером, а нужные файлы ещё не скачаны");
                        if (!Confirm("Скачать " + (on ? "новую" : "старую") + " графику с сервера " + current.Title + "? Размер: " + Megabytes(size) + " МБ.")) { Say("Графика не изменилась."); return; }
                        var shown = -1L;
                        await Graphics.DownloadAsync(missing, current.DownloadUrl, store, n =>
                        {
                            var mb = Megabytes(n);
                            if (mb == shown) return;
                            shown = mb;
                            Window.Dispatcher.BeginInvoke(new Action(() => { if (switching) Say("Скачиваю графику: " + mb + " из " + Megabytes(size) + " МБ"); }));
                        });
                        if (Launch.IsGameRunning()) throw new IOException("игра запущена. Файлы уже скачаны, закройте игру и переключите ещё раз");
                    }
                    await Task.Run(() => Graphics.Install(files, tag, game, store));
                }
                settings.Options[Graphics.Flag] = on;
                Save();
                done = true;
                Say((on ? "Новая графика включена." : "Старая графика включена.") + (list != null && list.Saved ? " Сервер не ответил, использован сохранённый список файлов." : ""));
            }
            catch (Exception e)
            {
                Say("Не удалось сменить графику: " + Reason(e) + ".");
            }
            finally
            {
                if (!done) graphicsBox.IsChecked = !on;
                Busy(false);
            }
        }

        /// <summary>Пока меняются файлы игры, нельзя начать вторую смену или запустить игру.</summary>
        private void Busy(bool on)
        {
            switching = on;
            if (filesLock != null) filesLock.Dispose();
            filesLock = on ? FilesLock.TryTake(folder) : null; // чтобы игру не запустили в это время с ярлыка
            graphicsBox.IsEnabled = play.IsEnabled = modernBox.IsEnabled = !on;
            checkFiles.IsEnabled = !on && GameFolder != null;
            ShowUpdateButtons();
            if (on) return;
            if (found != null && found.Game != null) found.ModernCore = FolderState.HasModernCore(found.Game); // только что меняли файлы
            ShowModernCore();
        }

        // ---------- ModernCore, бета ----------

        /// <summary>Переключатель показывает, лежит ли плагин в папке игры.</summary>
        private void ShowModernCore()
        {
            if (switching) return;
            var installed = found == null ? null : found.ModernCore;
            modernBox.IsEnabled = installed != null;
            switching = true; // это не игрок нажал, менять файлы не нужно
            modernBox.IsChecked = installed == true;
            switching = false;
        }

        private async Task ChangeModernCoreAsync(bool on)
        {
            var game = GameFolder;
            var release = PluginRelease.ModernCore;
            var store = Path.Combine(folder, ModernCore.StoreFolder);
            Busy(true);
            try
            {
                if (game == null) throw new IOException("не найдена папка с игрой");
                if (Launch.IsGameRunning()) throw new IOException("сначала закройте игру");
                if (on)
                {
                    var ready = await Task.Run(() => ModernCore.IsDownloaded(release, store));
                    if (!Confirm("Включить ModernCore " + release.Version + "?\n\nЭто сторонний плагин в бета-версии. Игра может вылетать, текстуры могут пропадать, а античит сервера может его не принять. " +
                        "Плагин получает те же права, что и игра.\n\n" + (ready ? "Плагин уже скачан." : "Лаунчер скачает его с GitHub, около " + Megabytes(release.Size) + " МБ."))) { Say("ModernCore не включён."); return; }
                    if (!ready)
                    {
                        Say("Скачиваю ModernCore...");
                        await ModernCore.DownloadAsync(release, store);
                        if (Launch.IsGameRunning()) throw new IOException("игра запущена. Плагин уже скачан, закройте игру и включите ещё раз");
                    }
                    await Task.Run(() => ModernCore.Enable(release, game, store));
                    Say("ModernCore включён, автоматическая отправка данных отключена. Его настройки открываются в игре клавишей F12.");
                }
                else
                {
                    await Task.Run(() => ModernCore.Disable(release, game, store));
                    Say("ModernCore выключен и убран из игры. Его настройки остались в ModernCore.ini.");
                }
            }
            catch (Exception e)
            {
                Say("Не удалось " + (on ? "включить" : "выключить") + " ModernCore: " + Reason(e) + ".");
            }
            finally { Busy(false); } // переключатель снова покажет то, что на самом деле лежит в игре
        }

        /// <summary>Причина ошибки простыми словами.</summary>
        internal static string Reason(Exception e)
        {
            if (e is TaskCanceledException) return "сервер не ответил";
            if (e is System.Net.Http.HttpRequestException) return "не получилось скачать с сервера, проверьте интернет";
            if (e is UnauthorizedAccessException) return "нет прав на запись в нужную папку";
            var code = e.HResult & 0xFFFF; // коды ошибок Windows
            if (e is IOException && (code == 32 || code == 33)) return "файл занят другой программой, закройте игру и официальный лаунчер";
            if (e is IOException && (code == 39 || code == 112)) return "на диске не хватает места";
            return e.GetBaseException().Message.TrimEnd('.');
        }

        private static long Megabytes(long bytes) { return (bytes + 999999) / 1000000; }

        // ---------- Запуск ----------

        /// <summary>Проверяет, что всё заполнено, и возвращает параметры запуска или null.</summary>
        private string Arguments(out string game, out Server server)
        {
            game = GameFolder;
            server = list.SelectedItem as Server;
            if (!Launch.IsValidNick(settings.Nick))
            {
                nickError.Visibility = Visibility.Visible;
                nick.Focus();
                Say("Введите ник.");
                return null;
            }
            if (server == null) { Say("Выберите сервер в списке."); return null; }
            if (found == null) { Say("Подождите, ищу игру на дисках."); return null; }
            if (game != null && !Launch.HasGame(game)) game = null; // папку успели убрать
            if (game == null) { Say("Не найдена папка с игрой. Нажмите «Скачать игру» или укажите " + Launch.GameExe + " в разделе «Файлы игры»."); return null; }
            var wrong = ExtraArguments.Error(settings.ExtraArguments);
            if (wrong != null)
            {
                GoTo("Game");
                extra.BringIntoView();
                extra.Focus();
                Say("Исправьте «Свои параметры»: " + wrong + ".");
                return null;
            }
            return Launch.BuildArguments(project, server, settings);
        }

        /// <param name="noScripts">Один раз без MoonLoader, см. NoScripts.cs.</param>
        private async void Play(bool noScripts = false)
        {
            if (switching) { Say("Подождите, меняются файлы игры."); return; } // двойной щелчок по серверу
            string game; Server server;
            var args = Arguments(out game, out server);
            if (args == null) return;
            if (noScripts && Launch.IsGameRunning()) { Say("Сначала закройте игру, потом нажмите «Запустить без скриптов»."); return; }
            if (Launch.IsGameRunning() && !AskView.Ask(Window, Window.Resources, "Игра уже запущена. Запустить ещё одну копию?", false)) return;
            try
            {
                var start = GameStart.Prepare(project, server, settings, game, folder, RegisteredDocuments, Documents, Confirm);
                if (start == null) { Say("Игра не запущена."); return; }
                play.IsEnabled = false;
                crashBar.Visibility = Visibility.Collapsed;
                var process = await Task.Run(() => start.Run(folder, noScripts));
                if (noScripts) RestoreScripts(process == null ? null : GameProcess.Open(process.Id));
                Watch(start.Record, process);
                RememberNick();
                Say("Игра запускается" + (noScripts ? " без скриптов" : "") + ": " + server.Name + ", ник " + settings.Nick + "." + (start.Dlls.Count > 0 ? " Загружено DLL: " + start.Dlls.Count + "." : "") + (start.CasingProblem == null ? "" : " Гильзу поменять не удалось: " + start.CasingProblem + "."));
                if (settings.CloseAfterStart)
                {
                    if (settings.KeepWindow) Window.WindowState = WindowState.Minimized; // закрытый лаунчер не сможет следить за окном игры
                    else Window.Close();
                }
            }
            catch (Exception e) { Say("Не удалось запустить игру: " + e.Message + "."); }
            finally { play.IsEnabled = true; ShowMods(); } // без скриптов раздел «Моды» показал бы, что MoonLoader не установлен
        }

        // ---------- Вылеты ----------

        /// <summary>Возвращает MoonLoader после запуска без скриптов. Лаунчер не завершится, пока это не сделано.</summary>
        internal static Task Restoring = Task.FromResult(true);

        private bool WithoutScriptsNow()
        {
            if (!NoScripts.IsPending(folder)) return false;
            Say("Игра запущена без скриптов. Подождите, пока MoonLoader вернётся на место, обычно это около минуты.");
            return true;
        }

        private async void RestoreScripts(GameProcess process)
        {
            var restoring = Task.Run(() => { using (process) return NoScripts.WaitAndRestore(folder, process); });
            Restoring = restoring;
            var done = await restoring;
            if (discarded) return;
            Say(done ? "MoonLoader снова на месте, в следующий раз игра запустится со скриптами." : "Вернуть MoonLoader пока не удалось. Лаунчер попробует ещё раз при следующем запуске.");
            FindFolder(false);
        }

        /// <summary>Игру могли запустить с ярлыка или закрыть лаунчер раньше неё.</summary>
        private void ContinueLastRun()
        {
            if (NoScripts.IsPending(folder) && Restoring.IsCompleted) RestoreScripts(null);
            var run = GameRun.Load(folder);
            if (run != null) Watch(run, run.Find());
        }

        /// <summary>Ждёт, пока игра закроется, и говорит, если она вылетела.</summary>
        private async void Watch(GameRun run, GameProcess process)
        {
            lastRun = run;
            CrashReport report;
            var canRestore = false;
            try
            {
                report = await Task.Run(() =>
                {
                    CrashReport r;
                    using (process) r = CrashReader.Judge(run, process, folder);
                    var game = Portable.FromSaved(run.Game, folder);
                    if (r == null || run.NoScripts || game == null) return r;
                    if (r.Worked) ScriptSets.MarkWorked(folder, game, run.Started);
                    else canRestore = r.CanSkipScripts && ScriptSets.CanRestore(folder, game);
                    return r;
                });
            }
            catch (Exception) { return; } // журналы не прочитались: лучше промолчать, чем показать ошибку вместо помощи
            if (discarded || run != lastRun) return; // за новым запуском следят отдельно
            run.Forget(folder);
            if (report == null) return;
            if (report.Kind == EndKind.Unclear) Say("Игру закрыли принудительно, или она вылетела: точно сказать нельзя.");
            else if (report.Kind == EndKind.Normal) { if (run.NoScripts && process != null) Say("Без скриптов игра закрылась как обычно. Если со скриптами она вылетает, включайте их по одному в разделе «Моды»."); }
            else
            {
                crash = report;
                Say(report.Title + ".");
                Get<TextBlock>("CrashText").Text = report.Title + ". " + report.Verdict;
                Get<Button>("CrashNoScripts").Visibility = report.CanSkipScripts ? Visibility.Visible : Visibility.Collapsed;
                Get<Button>("CrashRestore").Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed;
                crashBar.Visibility = Visibility.Visible;
            }
        }

        /// <summary>Скрипты менялись с тех пор, как игра последний раз работала: предлагает вернуть их.</summary>
        private void RestoreAfterCrash()
        {
            if (crash.Project != project.Title) { Say("Вылетела игра " + crash.Project + ". Сначала выберите её слева вверху."); return; }
            OpenMods();
            if (Get<Border>("ModsPlace").Visibility == Visibility.Visible && mods != null && mods.Game == GameFolder) mods.Restore();
        }

        private void ShowCrashDetails()
        {
            var view = new CrashView(crash, crash.ToText(LauncherVersion.ToString(), settings.Nicks.Concat(new[] { settings.Nick })), Window);
            view.Window.SourceInitialized += (s, e) => LookView.TitleBar(view.Window);
            view.Window.ShowDialog();
            if (view.WantsMods) OpenMods();
            if (view.WantsNoScripts) PlayWithoutScripts();
        }

        private void PlayWithoutScripts()
        {
            if (crash.Project != project.Title) { Say("Вылетела игра " + crash.Project + ". Сначала выберите её слева вверху."); return; }
            Play(true);
        }

        private void MakeShortcut()
        {
            string game; Server server;
            var args = Arguments(out game, out server);
            if (args == null) return;
            var name = project.Title + " " + server.Name + " - " + settings.Nick;
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            try
            {
                Shortcut.Create(Path.Combine(ShortcutFolder, name + ".lnk"), Assembly.GetExecutingAssembly().Location, QuickStart.Arguments(project, server, settings.Nick), folder, Path.Combine(game, Launch.GameExe));
                Say("Ярлык «" + name + "» создан на рабочем столе. Он сразу запускает игру с настройками лаунчера.");
            }
            catch (Exception e) { Say("Не удалось создать ярлык: " + e.Message); }
        }

        private void CopyCommand()
        {
            string game; Server server;
            var args = Arguments(out game, out server);
            if (args == null) return;
            try
            {
                Clipboard.SetText("\"" + Path.Combine(game, Launch.GameExe) + "\" " + args);
                Say("Команда запуска скопирована: " + args);
            }
            catch (COMException) { Say("Буфер обмена занят другой программой, попробуйте ещё раз."); }
        }

        // ---------- Мелочи ----------

        private void Say(string text) { status.Text = text; }

        /// <summary>Удаляет только settings.json лаунчера.</summary>
        public void Reset()
        {
            if (switching) { Say("Подождите, меняются файлы игры."); return; }
            try { File.Delete(settingsPath); }
            catch (Exception e) { Say("Не удалось удалить настройки: " + e.Message); return; }
            discarded = true; // старое окно больше ничего не сохраняет
            if (ResetDone != null) ResetDone();
        }

        private void Save()
        {
            if (discarded) return;
            try { settings.Save(settingsPath); }
            catch (Exception e) { Say("Не удалось сохранить настройки: " + e.Message); }
        }

        private static SolidColorBrush Brush(string color)
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
            catch (Exception) { return Brush(Palettes.Accents[0]); } // в settings.json вписали не цвет
        }

        private static void AutomationName(DependencyObject o, string name)
        {
            System.Windows.Automation.AutomationProperties.SetName(o, name);
        }

        private static bool IsInsideButton(DependencyObject o)
        {
            while (o != null && !(o is ListBoxItem))
            {
                if (o is ButtonBase) return true;
                o = VisualTreeHelper.GetParent(o);
            }
            return false;
        }
    }
}
