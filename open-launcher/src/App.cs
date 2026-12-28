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
[assembly: AssemblyVersion("1.6.0.0")]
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
            var saved = Path.Combine(folder, "settings.json");
            L.Language = L.Choose(Settings.Load(saved).Language, L.OfWindows(), File.Exists(saved));
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var error = e.ExceptionObject as Exception;
                if (error == null) return;
                var written = LauncherLog.Write(folder, Assembly.GetExecutingAssembly().GetName().Version, error, DateTime.Now);
                MessageBox.Show(L.T("Лаунчер закрывается из-за ошибки: ") + error.GetBaseException().Message + (written ? L.T("\n\nПодробности записаны в ") + LauncherLog.FileName + L.T(" рядом с лаунчером. Их можно приложить к сообщению об ошибке, личных данных там нет.") : ""),
                    "Open Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            };
            if (args.Length > 0 && args[0] == QuickStart.Flag)
            {
                // Окна лаунчера здесь нет, поэтому вопросы сами загружают оформление.
                Func<ResourceDictionary> look = () =>
                {
                    var s = Settings.Load(Path.Combine(folder, "settings.json"));
                    return LookView.LoadTheme(Palettes.Compute(s.Palette, s.LightLook, Palettes.SkyHour(s.SkyTime, DateTime.Now.TimeOfDay.TotalHours), s.Accent, null));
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

    public sealed partial class MainView
    {
        private static string NotChecked { get { return L.T("Файлы ещё не проверялись."); } }
        private static readonly string[] Pages = { "Servers", "Builds", "Mods", "Game", "Files", "Launcher" };

        public readonly Window Window;

        /// <summary>Настройки сброшены или выбран другой язык, окно нужно открыть заново.</summary>
        public event Action ResetDone;

        /// <summary>Вопрос «да или нет». Проверки подставляют сюда готовый ответ.</summary>
        public Func<string, bool> Confirm;
        /// <summary>Вопрос перед заменой файлов игры, из которого можно открыть их перечень.</summary>
        public Func<string, List<FileChange>, bool> ConfirmFiles;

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
        private string signature = "", lastNote = "";     // lastNote: последнее важное сообщение, для отчёта об ошибке
        private DateTime serversTime;                    // когда получен показанный список серверов
        private Action showUpdateFiles = () => { };      // перечень файлов для найденного обновления

        private readonly ListBox list;
        private readonly TextBox nick, search, gameFolder, extra;
        private readonly TextBlock extraInfo, status, filesState, updateText, preloadInfo;
        private readonly Border updateBar, launcherBar, crashBar, nickError;
        private readonly LookView look;
        private readonly DispatcherTimer motionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private bool gameRunning, showingLook;
        private string whyEmpty = L.T("Загружаю список серверов..."); // почему серверов нет, если это не из-за поиска
        private readonly StackPanel savedNicks;
        private readonly Button play, checkFiles;

        public MainView(string launcherFolder)
        {
            folder = launcherFolder;
            settingsPath = Path.Combine(folder, "settings.json");
            var known = File.Exists(settingsPath);
            settings = Settings.Load(settingsPath);
            if (!known) settings.LookSeen = Settings.LookNow; // новому игроку не с чем сравнивать, рассказывать о новом оформлении незачем
            settings.Language = L.Language; // уже выбран в Main
            project = Project.ById(settings.Project);

            Window = (Window)XamlFile.Load("MainWindow.xaml");
            Window.Resources = LookView.LoadTheme(Palettes.Compute(settings.Palette, settings.LightLook, Palettes.SkyHour(settings.SkyTime, DateTime.Now.TimeOfDay.TotalHours), settings.Accent, null));
            look = new LookView(Window.Resources, Get<Border>("Band"), Get<Grid>("BandArt"));

            list = Get<ListBox>("Servers");
            nick = Get<TextBox>("Nick");
            search = Get<TextBox>("Search");
            gameFolder = Get<TextBox>("Folder");
            status = Get<TextBlock>("Status");
            nickError = Get<Border>("NickError");
            savedNicks = Get<StackPanel>("SavedNicks");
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
            ConfirmFiles = (text, files) => AskView.Ask(Window, Window.Resources, text, true, L.T("Что изменится"), w => ShowFiles(files, w));

            AskReset = plan =>
            {
                var view = new ResetView(project, plan, Portable.IsBeside(plan.Game, folder), Window);
                view.Window.SourceInitialized += (s, e) => LookView.TitleBar(view.Window);
                return view.Ask();
            };

            WireBand();
            BuildControls();
            WireEvents();
            WireLanguage();
            WireBuilds();
            WirePc();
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
                r.SetResourceReference(FrameworkElement.StyleProperty, "BandChoice");
                r.Checked += async (s, e) =>
                {
                    project = item;
                    settings.Project = item.Id;
                    Save();
                    servers = new List<Server>();
                    ShowOnline("", false);
                    whyEmpty = L.T("Загружаю список серверов...");
                    ShowServers();
                    if (Get<RadioButton>("NavLauncher").IsChecked == true) ShowLookChoices();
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
                var r = new RadioButton { Content = m == 0 ? L.T("Не задавать") : m.ToString(), GroupName = "memory", IsChecked = m == settings.Memory };
                r.Checked += (s, e) => { settings.Memory = value; Save(); };
                var row = Get<Grid>("Memory");
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(m == 0 ? 2.1 : 1, GridUnitType.Star) });
                Grid.SetColumn(r, row.Children.Count);
                row.Children.Add(r);
            }

            foreach (var o in GameOption.All)
            {
                var option = o;
                var c = Option(o.Title, o.Hint, L.T("Параметр: ") + o.Flag);
                c.IsChecked = settings.IsOn(o);
                RoutedEventHandler changed = (s, e) => { settings.Options[option.Flag] = c.IsChecked == true; Save(); };
                if (option.Flag == Graphics.Flag)
                {
                    graphicsBox = c;
                    changed = async (s, e) => { if (!switching) await ChangeGraphicsAsync(c.IsChecked == true); };
                }
                c.Checked += changed;
                c.Unchecked += changed;
                Get<Panel>(Array.IndexOf(SpeedOptions, o.Flag) >= 0 ? "OptionsSpeed" : Array.IndexOf(MenuOptions, o.Flag) >= 0 ? "OptionsMenu" : "OptionsLook").Children.Add(c);
                if (option.Flag == Graphics.Flag) AddParticlesBox();
            }

            SpeedLimit.Set(settings.SpeedLimit);
            foreach (var x in SpeedLimit.Choices)
            {
                var value = x;
                var r = new RadioButton { Content = x == 0 ? L.T("Выкл") : x.ToString(), GroupName = "speed", IsChecked = x == settings.SpeedLimit };
                AutomationName(r, x == 0 ? L.T("Без лимита скорости") : L.T("Лимит {0} Мбит/с", x));
                r.Checked += (s, e) => { settings.SpeedLimit = value; SpeedLimit.Set(value); Save(); };
                Get<Panel>("SpeedChoices").Children.Add(r);
            }

            for (var i = 0; i < Cdn.Kinds.Length; i++)
            {
                var index = i;
                var c = new CheckBox { Content = L.T(Cdn.Kinds[i]), IsChecked = settings.ReserveCdn[i] };
                AutomationName(c, L.T("Резервный CDN: ") + L.T(Cdn.Kinds[i]));
                RoutedEventHandler changed = (s, e) => { settings.ReserveCdn[index] = c.IsChecked == true; Save(); };
                c.Checked += changed;
                c.Unchecked += changed;
                Get<Panel>("CdnKinds").Children.Add(c);
            }

            for (var i = 0; i < Palettes.All.Length; i++)
            {
                var id = Palettes.All[i];
                var r = new RadioButton { Content = L.T(Palettes.Titles[i]), ToolTip = L.T(Palettes.Hints[i]), Tag = id, GroupName = "palette", IsChecked = settings.Palette == id };
                r.SetResourceReference(FrameworkElement.StyleProperty, "Swatch");
                r.Checked += (s, e) => { settings.Palette = id; ChangeLook(); };
                Get<Panel>("PaletteChoices").Children.Add(r);
            }
            for (var i = 0; i < Palettes.Skies.Length; i++)
            {
                var id = Palettes.Skies[i];
                var r = new RadioButton { Content = L.T(Palettes.SkyTitles[i]), Tag = id, GroupName = "sky" };
                r.SetResourceReference(FrameworkElement.StyleProperty, "Swatch");
                AutomationName(r, L.T("Небо: ") + L.T(Palettes.SkyTitles[i]));
                // У палитры без неба не отмечено ни одно, поэтому нажать можно любое.
                r.Checked += (s, e) =>
                {
                    if (showingLook) return;
                    settings.SkyTime = id;
                    if (settings.Palette == Palettes.Horizon || settings.Palette == Palettes.Sky) ChangeLook();
                    else PaletteChoice(Palettes.Horizon).IsChecked = true;
                };
                Get<Panel>("SkyChoices").Children.Add(r);
            }
            Get<RadioButton>(settings.LightLook ? "LightLook" : "DarkLook").IsChecked = true;
            Get<RadioButton>("LightLook").Checked += (s, e) => { settings.LightLook = true; ChangeLook(); };
            Get<RadioButton>("DarkLook").Checked += (s, e) => { settings.LightLook = false; ChangeLook(); };

            for (var i = 0; i < Palettes.Accents.Length; i++)
            {
                var color = Palettes.Accents[i];
                var b = new Button { ToolTip = L.T(Palettes.AccentTitles[i]), Background = Brush(color) };
                b.SetResourceReference(FrameworkElement.StyleProperty, "ColorDot");
                AutomationName(b, L.T("Свой цвет: ") + L.T(Palettes.AccentTitles[i]));
                b.Click += (s, e) =>
                {
                    settings.Accent = color;
                    var own = PaletteChoice(Palettes.Own);
                    if (own.IsChecked == true) ChangeLook(); else own.IsChecked = true;
                };
                Get<StackPanel>("Accents").Children.Add(b);
            }
        }

        // Остальные переключатели игры попадают в группу «Картинка и окно».
        private static readonly string[] SpeedOptions = { "-t", "-ldo", "-16bpp", "-use_d3dx9_43" }, MenuOptions = { "-x", "-auth_cef_enable", "-offcef", "-show_dialog_ids" };

        /// <summary>Переключатель с пояснением: название, под ним что изменится.</summary>
        private static CheckBox Option(string title, string hint, string tip)
        {
            var note = new TextBlock { Text = hint };
            note.SetResourceReference(FrameworkElement.StyleProperty, "Note");
            var box = new CheckBox { VerticalContentAlignment = VerticalAlignment.Top, ToolTip = tip, Content = new StackPanel { Children = { new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }, note } } };
            AutomationName(box, title);
            System.Windows.Automation.AutomationProperties.SetHelpText(box, hint);
            return box;
        }

        private RadioButton PaletteChoice(string id) { return Get<Panel>("PaletteChoices").Children.OfType<RadioButton>().First(r => (string)r.Tag == id); }

        private void WireEvents()
        {
            nick.Text = settings.Nick;
            nick.TextChanged += (s, e) =>
            {
                settings.Nick = nick.Text.Trim();
                ShowNick();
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
                if (keep.Check(DateTime.UtcNow)) Note(L.T("Игра несколько раз подряд свернулась, попробую вернуть её снова через ") + (int)KeepWindow.PauseTime.TotalSeconds + L.T(" секунд."));
            };

            Get<Button>("Refresh").Click += async (s, e) => await LoadServersAsync();
            foreach (var page in Pages)
            {
                var name = page;
                Get<RadioButton>("Nav" + page).Checked += (s, e) => ShowPage(name);
            }
            foreach (var name in new[] { "Browse", "BrowseNow" }) Get<Button>(name).Click += (s, e) => BrowseFolder();
            Bind("Animation", settings.Animation, on => { settings.Animation = on; ShowMotion(); });
            Get<Button>("ChooseLook").Click += (s, e) => { settings.LookSeen = Settings.LookNow; Save(); ShowUpdateButtons(); GoTo("Launcher"); };
            Get<Button>("HideLook").Click += (s, e) => { settings.LookSeen = Settings.LookNow; Save(); ShowUpdateButtons(); };
            Get<Button>("MakeShortcut").Click += (s, e) => MakeShortcut();
            Get<Button>("CopyCommand").Click += (s, e) => CopyCommand();
            Get<Button>("ResetSettings").Click += (s, e) =>
            {
                if (AskView.Ask(Window, Window.Resources, L.T("Удалить ники, избранное и все настройки лаунчера?\n\nИгру это не затронет."), false)) Reset();
            };
            checkFiles.Click += async (s, e) => await CheckFilesAsync(true);
            foreach (var name in new[] { "UpdateGame", "UpdateNow" }) Get<Button>(name).Click += async (s, e) => await UpdateGameAsync(false);
            Get<Button>("RepairGame").Click += async (s, e) => await UpdateGameAsync(true);
            Get<Button>("ResetGame").Click += async (s, e) => await ResetGameAsync();
            Get<Button>("StopUpdate").Click += (s, e) => { stopUpdate = true; Say(L.T("Останавливаю...")); };
            Get<Button>("UpdateFiles").Click += (s, e) => showUpdateFiles();
            Get<Button>("HideUpdate").Click += (s, e) => HideUpdate();
            Get<TextBlock>("LauncherVersion").Text = L.T("Установлена версия {0}. Без вашего согласия ничего не ставится", LauncherVersion);
            Get<Button>("ReportProblem").Click += (s, e) => ReportProblem();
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
                if (settings.SkyTime == Palettes.Clock && look.Drifted(DateTime.Now.TimeOfDay.TotalHours)) ShowLook(); // небо идёт за часами, даже если окно не трогают
                gameRunning = await Task.Run(() => Launch.IsGameRunning());
                ShowMotion();
            };
            Window.StateChanged += (s, e) => ShowMotion();
            Window.SourceInitialized += (s, e) => LookView.TitleBar(Window, true);
            Window.Loaded += async (s, e) => { timer.Start(); motionTimer.Start(); ShowMotion(); keepTimer.IsEnabled = settings.KeepWindow; FindFolder(true); ContinueLastRun(); if (settings.CheckUpdates) { var ignored = CheckLauncherAsync(false); } await LoadServersAsync(); await FolderReadyAsync(); if (settings.CheckUpdates) await CheckFilesAsync(false); };
            Window.Closing += (s, e) => { if (installing) { e.Cancel = true; Say(L.T("Подождите, обновление устанавливается.")); } };
            Window.Closing += (s, e) => { if (e.Cancel) return; stopUpdate = true; timer.Stop(); motionTimer.Stop(); keepTimer.Stop(); Save(); };
        }

        /// <summary>Подсказка под полем своих параметров: ошибка, предупреждение или обычное пояснение.</summary>
        private void ShowExtra()
        {
            var error = ExtraArguments.Error(settings.ExtraArguments);
            var warning = error == null ? ExtraArguments.Warning(settings.ExtraArguments) : null;
            extraInfo.Text = error != null ? L.T("Ошибка: ") + error + "."
                : warning != null ? L.T("Осторожно: ") + warning + "."
                : L.T("Через пробел, например --arz-renderer=auto. Незнакомый игре параметр может сбить и остальные.");
            extraInfo.SetResourceReference(TextBlock.ForegroundProperty, error != null ? "Danger" : warning != null ? "Warn" : "Muted");
        }

        /// <summary>Это настройка самой игры, а не параметр запуска, поэтому её нет в GameOption. См. Particles.cs.</summary>
        private void AddParticlesBox()
        {
            particlesBox = Option(L.T("Старые частицы"), L.T("Кровь, искры, дым и гильзы как до Arizona Future"),
                L.T("Включает в игре «Эффекты частиц: Классические», а старую гильзу берёт из файлов самой игры"));
            // Click, а не Checked: когда галочку меняет ShowParticles, писать ничего не нужно.
            // Гильза меняется перед запуском игры, см. GameStart.Run: тогда учтётся и выбор, сделанный в самой игре.
            particlesBox.Click += (s, e) =>
            {
                var old = particlesBox.IsChecked == true;
                if (Particles.TrySet(old)) Say((old ? L.T("Старые") : L.T("Новые")) + L.T(" частицы включены. ") + (Launch.IsGameRunning() ? L.T("Перезапустите игру, чтобы их увидеть.") : L.T("Вы увидите их, когда запустите игру.")));
                else Fail(L.T("Не удалось сохранить выбор частиц. Поменяйте его в настройках игры: «Эффекты частиц»."));
                ShowParticles();
            };
            Get<Panel>("OptionsLook").Children.Add(particlesBox);
            ShowParticles();
        }

        /// <summary>Показывает то, что сейчас выбрано в игре.</summary>
        private void ShowParticles()
        {
            particlesBox.IsEnabled = Particles.IsFor(project);
            ((TextBlock)((StackPanel)particlesBox.Content).Children[1]).Text = particlesBox.IsEnabled ? L.T("Кровь, искры, дым и гильзы как до Arizona Future") : L.T("Только для Arizona");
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
            FoldBand(page == "Servers");
            PlaceToast();
            if (page == "Launcher") ShowLookChoices();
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
            settings.LookSeen = Settings.LookNow;
            Save();
            ShowUpdateButtons();
            ShowLook();
            ShowLookChoices();
        }

        /// <summary>Картинки палитр и неба и пояснения под ними. Рисуются, только когда открыт раздел «Лаунчер».</summary>
        private void ShowLookChoices()
        {
            var forest = project.Id == "rodina";
            var hour = Palettes.SkyHour(settings.SkyTime, DateTime.Now.TimeOfDay.TotalHours);
            foreach (var r in Get<Panel>("PaletteChoices").Children.OfType<RadioButton>()) r.Background = LookView.Preview((string)r.Tag, settings.Accent, hour, forest);
            var withSky = settings.Palette == Palettes.Sky ? Palettes.Sky : Palettes.Horizon;
            showingLook = true; // отмечено только то, что сейчас действует
            foreach (var r in Get<Panel>("SkyChoices").Children.OfType<RadioButton>())
            {
                r.Background = LookView.SkyPreview(withSky, (string)r.Tag, settings.Accent, forest);
                r.IsChecked = settings.Palette == withSky && settings.SkyTime == (string)r.Tag;
            }
            showingLook = false;
            var dots = Get<StackPanel>("Accents").Children;
            for (var i = 0; i < dots.Count; i++)
            {
                var chosen = settings.Palette == Palettes.Own && settings.Accent == Palettes.Accents[i];
                ((Button)dots[i]).Tag = chosen ? "chosen" : null;
                System.Windows.Automation.AutomationProperties.SetItemStatus(dots[i], chosen ? L.T("Выбрана") : "");
            }
            Get<TextBlock>("PaletteHint").Text = L.T(Palettes.Hints[Array.IndexOf(Palettes.All, settings.Palette)]);
            Get<TextBlock>("SkyHint").Text = settings.Palette == withSky ? L.T("Меняется по часам компьютера или остаётся таким, как вы выбрали") : L.T("У этой палитры неба нет. Выберите небо, и включится «Горизонт»");
        }

        /// <summary>Красит окно под палитру, выбранный сервер и время.</summary>
        private void ShowLook()
        {
            var server = ChosenServer;
            var hour = Palettes.SkyHour(settings.SkyTime, DateTime.Now.TimeOfDay.TotalHours);
            var forest = project.Id == "rodina";
            var colors = Palettes.Compute(settings.Palette, settings.LightLook, hour, settings.Accent, server, forest);
            look.Show(colors, hour, Palettes.Fullness(server), forest, settings.Animation && LookView.CanMove && Window.IsLoaded);
            foreach (var s in servers) s.SetBarFill(look.BarFor(s, s == server));
            LookView.TitleBar(Window, true);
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
                var asked = ServerList.LoadAsync(current, Net.GetAsync);
                if (servers.Count == 0 && await Task.WhenAny(asked, Task.Delay(2000)) != asked && current == project)
                {
                    ShowSavedServers(current, cache); // адреса отвечают медленно, но выбрать сервер уже можно
                    if (servers.Count > 0) ShowOnline(ServerList.StaleText(serversTime, DateTime.Now), true);
                }
                var json = await asked;
                var fresh = ServerList.Parse(json, current.Id);
                if (current != project) return; // пока грузили, выбрали другой проект
                foreach (var s in fresh) s.CopyPing(servers.FirstOrDefault(x => x.Host == s.Host));
                servers = fresh;
                serversTime = DateTime.Now;
                ShowServers();
                ShowOnline(L.T("Обновлено в {0}", DateTime.Now.ToString("HH:mm")), false);
                try { File.WriteAllText(cache, json); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            catch (Exception e)
            {
                if (current != project) return;
                if (servers.Count == 0) ShowSavedServers(current, cache);
                // Список прошлый, акция могла уже закончиться.
                if (servers.Any(s => s.Experience > 0)) { foreach (var s in servers) s.Experience = 0; ShowServers(); }
                var reason = e is TaskCanceledException ? L.T("сервер не ответил за 15 секунд") : e.GetBaseException().Message;
                ShowOnline((servers.Count > 0 ? ServerList.StaleText(serversTime, DateTime.Now) + ". " : "") + L.T("Не удалось обновить онлайн: ") + reason, true);
                whyEmpty = L.T("Список серверов не загрузился. Проверьте интернет и нажмите «Обновить».");
                ShowEmptyList();
            }
            var ignored = MeasurePingsAsync(); // пинг появится сам, ждать его незачем
        }

        /// <summary>Список с прошлого раза, сохранённый на диске. Акции из него не показываются: они могли уже закончиться.</summary>
        private void ShowSavedServers(Project current, string cache)
        {
            try
            {
                if (!File.Exists(cache)) return;
                var saved = ServerList.Parse(File.ReadAllText(cache), current.Id);
                foreach (var s in saved) s.Experience = 0;
                serversTime = File.GetLastWriteTime(cache);
                servers = saved;
                ShowServers();
            }
            catch (Exception) { /* сохранённый список испорчен, остаёмся без него */ }
        }

        /// <summary>Над списком: сколько сейчас играют и когда это узнали. Не получилось обновить, тоже написано здесь.</summary>
        private void ShowOnline(string updated, bool failed)
        {
            Get<TextBlock>("OnlineText").Text = servers.Count == 0 || failed ? "" : L.T("Сейчас играют {0}", servers.Sum(x => x.Online).ToString("N0", L.Culture));
            var text = Get<TextBlock>("UpdatedText");
            text.Text = updated;
            text.ToolTip = failed ? updated : null;
            text.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Warn" : "Muted");
        }

        private void ShowEmptyList()
        {
            var empty = Get<TextBlock>("ServersEmpty");
            empty.Text = list.Items.Count > 0 ? "" : servers.Count > 0 ? L.T("Такого сервера нет. Проверьте название или номер.") : whyEmpty;
            empty.Visibility = empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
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

            var focused = list.IsKeyboardFocusWithin; // список собирается заново, фокус с клавиатуры иначе потерялся бы
            filling = true;
            ServerPanel.Tip = text.Length == 0 && shown.Count > 0 && !shown.Any(s => s.Favorite);
            list.ItemsSource = shown;
            list.SelectedItem = shown.FirstOrDefault(s => s.Number == last);
            filling = false;
            ShowListHeads();
            ShowEmptyList();
            ShowPlayText();
            if (focused) FocusServer(false);
        }

        private string Key(Server s) { return project.Id + ":" + s.Number; }

        private void ToggleFavorite(Server s)
        {
            if (!settings.Favorites.Remove(Key(s))) settings.Favorites.Add(Key(s));
            Save();
            ShowServers();
        }

        // ---------- Ники ----------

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
            public string Game, DllProblem, SwapProblem; // SwapProblem: почему не удалось закончить прерванное переключение сборки
            public List<string> Dlls = new List<string>();
            public bool? ModernCore; // null, если узнать не удалось
            public bool MoonLoader;
            public int Broken;       // включённые скрипты, которым чего-то не хватает

            public static FolderState Read(Project project, string saved, string launcher)
            {
                var state = new FolderState { SwapProblem = FinishSwap(launcher) };
                state.Game = GameStart.FindFolder(project, saved, launcher);
                if (state.Game == null) return state;
                if (!NoScripts.IsPending(launcher) && !Launch.IsGameRunning()) NoScripts.RestoreLeft(state.Game);
                try { state.Dlls = Preload.Find(state.Game); }
                catch (Exception e) { state.DllProblem = e.Message; }
                state.ModernCore = HasModernCore(state.Game);
                state.MoonLoader = OpenLauncher.MoonLoader.IsInstalled(state.Game);
                try { state.Broken = OpenLauncher.Mods.Find(OpenLauncher.Mods.FolderOf(state.Game)).Count(m => m.Enabled && m.HasProblem); }
                catch (Exception) { } // о папке, которая не читается, скажет раздел «Моды»
                return state;
            }

            /// <summary>Доводит до конца переключение сборки, которое прервали, например выключив компьютер.</summary>
            private static string FinishSwap(string launcher)
            {
                if (!Swap.IsPending(launcher)) return null;
                using (var files = FilesLock.TryTake(launcher))
                {
                    if (files == null) return null; // переключение идёт прямо сейчас
                    try { Swap.Recover(launcher); return null; }
                    catch (Exception e) { return Reason(e); }
                }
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
            if (state.SwapProblem != null) Fail(L.T("Переключение сборки прервалось, и закончить его пока не получилось: {0}. Лаунчер попробует снова.", state.SwapProblem));
            ShowBroken(state.Broken);
            if (moved) { ShowFolder(); var ignored = CheckPcAsync(false); }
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
            gameFolder.Text = f ?? (found == null ? L.T("Ищу игру...") : L.T("Не найдена"));
            gameFolder.ToolTip = f;
            checkFiles.IsEnabled = f != null;
            ShowPreload();
            ShowModernCore();
            ShowPortable();
            ShowMods();
            ShowBuilds();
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
            Get<TextBlock>("NoGameText").Text = L.T("Игра ") + project.Title + L.T(" не найдена. Её можно скачать в папку лаунчера или указать готовую.");
            Get<Border>("LookBar").Visibility = settings.LookSeen < Settings.LookNow && found != null && Get<Border>("NoGameBar").Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("WithMoonLoaderText").Text = found != null && found.MoonLoader
                ? L.T("Перенести MoonLoader со скриптами и настройками из ") + GameFolder
                : L.T("Поставить MoonLoader с библиотеками для скриптов .lua, около 30 МБ");
        }

        private void ShowPortable()
        {
            ShowUpdateButtons();
            Get<TextBlock>("PortableState").Text = found == null ? "" : Portable.IsBeside(GameFolder, folder)
                ? L.T("Включён. Игра лежит рядом с лаунчером: эту папку можно переносить целиком. Настройки, чат-логи и скриншоты игра пишет в папку ") + Portable.ProfileFolder + L.T(", а не в «Документы».")
                : L.T("Чтобы носить игру с собой, скачайте её сюда кнопкой ниже или скопируйте её папку ") + project.Id + L.T(" в папку ") + Portable.GameFolderName + L.T(" рядом с лаунчером.");
        }

        // ---------- Моды ----------

        private void OpenMods() { GoTo("Mods"); }

        /// <summary>Показывает скрипты нынешней папки игры или объясняет, почему сейчас их менять нельзя.</summary>
        private void ShowMods()
        {
            var game = GameFolder;
            var why = found == null ? L.T("Ищу игру...")
                : game == null ? L.T("Сначала нужна игра: скачайте её или укажите папку в разделе «Файлы игры».")
                : resetting ? L.T("Подождите, игра сбрасывается.")
                : NoScripts.IsPending(folder) ? L.T("Игра запущена без скриптов. Подождите, пока MoonLoader вернётся на место, обычно это около минуты.") : null;
            var place = Get<Border>("ModsPlace");
            place.Visibility = why == null ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("NoMods").Text = why ?? "";
            if (why != null || Get<RadioButton>("NavMods").IsChecked != true) return;
            if (mods == null || mods.Game != game)
            {
                var view = mods = new ModsView(project, game, Window, Path.Combine(folder, MoonLoader.StoreFolder), folder);
                view.Counted += count => { if (view == mods && view.Game == GameFolder) ShowBroken(count); };
                ShowBroken(view.Broken);
                view.Build = buildName;
            }
            else mods.Refresh();
            place.Child = mods.View;
        }

        // ---------- Свои DLL ----------

        private void ShowPreload()
        {
            Badge("Game", settings.PreloadDlls ? "!" : null, L.T("Включена загрузка своих DLL")); // видно из любого раздела
            preloadInfo.Visibility = settings.PreloadDlls ? Visibility.Visible : Visibility.Collapsed;
            if (!settings.PreloadDlls) return;
            preloadInfo.Text = found == null ? L.T("Ищу игру...")
                : found.DllProblem != null ? L.T("Не удалось прочитать ") + Preload.FolderName + ": " + found.DllProblem
                : found.Dlls.Count == 0 ? L.T("Загружать нечего: в папке игры нет ") + Preload.FolderName + L.T(" с файлами .dll.")
                : L.T("Загрузятся: ") + string.Join(", ", found.Dlls.Select(Path.GetFileName)) + L.T(". Они получат доступ к игре, вашим файлам и паролям. Загружайте только то, чему доверяете.");
        }

        private void BrowseFolder()
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = L.T("Укажите ") + Launch.GameExe + L.T(" проекта ") + project.Title,
                Filter = Launch.GameExe + "|" + Launch.GameExe,
                InitialDirectory = GameFolder ?? ""
            };
            if (d.ShowDialog(Window) != true) return;
            var game = Path.GetDirectoryName(d.FileName);
            if (!CanWork()) return;
            KeepBuilds(project, GameFolder, game, null);
            settings.GameFolders[project.Id] = Portable.ToSaved(game, folder);
            Save();
            var ignored = BuildChangedAsync();
        }

        /// <summary>Сверяет файлы с официальным списком. При запуске лаунчера вызывается сама, если это не выключено.</summary>
        private async Task CheckFilesAsync(bool manual)
        {
            var current = project;
            var game = GameFolder;
            if (checking || switching || game == null) return;
            Func<bool> same = () => current == project && game == GameFolder; // пока шла проверка, могли выбрать другой проект или сборку
            checking = true;
            checkFiles.IsEnabled = false;
            updateBar.Visibility = Visibility.Collapsed;
            filesState.Text = L.T("Проверяю файлы игры...");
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
                    if (Portable.IsBeside(game, folder)) plan = PlanUpdate(current, game, json, installed, null, true);
                    else report = FileCheck.Compare(json, game);
                    FileList.Save(json, FileList.SavedPath(folder, current)); // пригодится для смены графики без интернета
                    return report;
                });
                if (same() && plan != null) ShowPlan(plan, game, manual);
                else if (same()) ShowReport(r, manual);
                // Если графику успели сменить во время сверки, результат уже устарел.
                if (same() && !switching && changes == graphicsChanges && installed != null) ShowGraphics(installed == Graphics.New);
            }
            catch (Exception e)
            {
                if (same()) filesState.Text = L.T("Проверить файлы не удалось: ") + e.GetBaseException().Message;
            }
            finally
            {
                checking = false;
                checkFiles.IsEnabled = GameFolder != null;
            }
            // Пока шла проверка, выбрали другую игру: проверяем и её.
            if (same() || !settings.CheckUpdates) return;
            await FolderReadyAsync();
            if (GameFolder == null) return;
            await CheckFilesAsync(false);
        }

        private void ShowReport(FileReport r, bool manual)
        {
            if (r.Ok)
            {
                filesState.Text = L.T("Игра обновлена: все файлы (") + r.Checked + L.T(") совпадают с официальными.");
                return;
            }
            var all = r.Changed.Concat(r.Missing).ToList();
            Get<Button>("UpdateNow").Visibility = Get<Button>("UpdateFiles").Visibility = Visibility.Collapsed; // эту копию обновляет официальный лаунчер
            filesState.Text = L.T("Отличается файлов: ") + r.Changed.Count + L.T(", отсутствует: ") + r.Missing.Count + ".";
            signature = r.Signature;
            string hidden;
            if (!manual && settings.HiddenUpdates.TryGetValue(project.Id, out hidden) && hidden == signature) return;
            updateText.Text = L.T("Похоже, вышло обновление игры. Не совпадают файлы: ") + string.Join(", ", all.Take(3)) +
                (all.Count > 3 ? L.T(" и ещё {0}", all.Count - 3) : "") +
                L.T(". Обновите игру в официальном лаунчере, иначе сервер может не пустить. Если это ваши моды, нажмите «Скрыть».");
            updateBar.Visibility = Visibility.Visible;
        }

        // ---------- Обновление портативной игры ----------

        /// <summary>Сверяет портативную игру со списком и запоминает совпавшие файлы.</summary>
        /// <param name="full">Полная сверка для починки и сброса или null.</param>
        /// <param name="leaveReplaced">Не считать обновлением файлы, которые заменил игрок.</param>
        private UpdatePlan PlanUpdate(Project current, string game, string json, string graphics, FullCheck full = null, bool leaveReplaced = false)
        {
            if (Swap.IsPending(folder)) throw new IOException(L.T("переключение сборки ещё не закончено"));
            var tag = graphics ?? (settings.IsOn(GameOption.All.First(o => o.Flag == Graphics.Flag)) ? Graphics.New : Graphics.Old);
            var path = GameUpdate.InstalledPath(folder, current, game);
            // В installed-*.json записаны файлы только тех игр, что лежат рядом с лаунчером. Новая установка идёт туда же.
            var own = Portable.IsBeside(game, folder);
            var known = own ? GameUpdate.LoadInstalled(path) : new Dictionary<string, string>();
            var plan = GameUpdate.Check(GameUpdate.Parse(json, tag), game, known, full);
            if (leaveReplaced) GameUpdate.LeaveReplaced(plan, game, known);
            if (own) GameUpdate.SaveInstalled(path, known);
            return plan;
        }

        /// <summary>Возвращает на место файлы, если прошлую установку прервали, например выключили компьютер.</summary>
        private void Recover(Project current, string game, string json, string graphics, string backup)
        {
            var known = Portable.IsBeside(game, folder) ? GameUpdate.LoadInstalled(GameUpdate.InstalledPath(folder, current, game)) : new Dictionary<string, string>();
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
                    Window.Dispatcher.BeginInvoke(new Action(() => { if (switching && !stopUpdate && !installing) Say(L.T("Проверяю все файлы игры: ") + percent + "%"); }));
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
            var path = GameUpdate.InstalledPath(folder, current, game);
            var known = own ? GameUpdate.LoadInstalled(path) : new Dictionary<string, string>();
            install(known);
            if (own) GameUpdate.SaveInstalled(path, known);
        }

        private void ShowFiles(List<FileChange> files, Window owner)
        {
            UpdateFilesWindow.Create(files, owner, Window.Resources).ShowDialog();
        }

        private void ShowPlan(UpdatePlan plan, string game, bool manual)
        {
            var kept = plan.Kept.Count == 0 ? "" : L.T(" Ваши изменённые настройки (") + plan.Kept.Count + L.T(") не трогаю: ") + Names(plan.Kept) + ".";
            if (plan.Replaced.Count > 0) kept += L.T(" Файлы игры, заменённые вами или сборкой ({0}), не трогаю: {1}. Вернуть официальные может «Починить игру».", plan.Replaced.Count, Names(plan.Replaced.Select(f => f.Target)));
            if (plan.Download.Count == 0)
            {
                filesState.Text = L.T("Портативная игра обновлена, проверено файлов: ") + plan.Checked + "." + kept;
                return;
            }
            filesState.Text = L.T("Нужно обновить файлов: ") + plan.Download.Count + "." + kept;
            signature = plan.Signature;
            var files = UpdateFiles.Of(plan, game, false);
            showUpdateFiles = () => ShowFiles(files, Window);
            string hidden;
            if (!manual && settings.HiddenUpdates.TryGetValue(project.Id, out hidden) && hidden == signature) return;
            updateText.Text = L.T("Есть обновление портативной игры: файлов ") + plan.Download.Count + ", " + Megabytes(plan.Size) + L.T(" МБ. Без него сервер может не пустить. Не совпадают: ") + Names(plan.Download.Select(f => f.Target)) + ".";
            Get<Button>("UpdateNow").Visibility = Get<Button>("UpdateFiles").Visibility = Visibility.Visible;
            updateBar.Visibility = Visibility.Visible;
        }

        private static string Names(IEnumerable<string> files)
        {
            var all = files.ToList();
            return string.Join(", ", all.Take(3)) + (all.Count > 3 ? L.T(" и ещё {0}", all.Count - 3) : "");
        }

        /// <param name="repair">
        /// «Починить игру»: читает содержимое всех файлов, а не только размер и время, и работает с любой папкой игры.
        /// Иначе «Обновить игру», только для игры рядом с лаунчером.
        /// </param>
        private async Task UpdateGameAsync(bool repair)
        {
            if (switching) return;
            if (checking) { Say(L.T("Подождите, идёт проверка файлов.")); return; }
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
                Say(L.T("Сверяю файлы игры..."));
                var json = await Net.GetAsync(current.FilesUrl);
                var running = Launch.IsGameRunning();
                if (repair) Get<Button>("StopUpdate").Visibility = Visibility.Visible;
                var plan = await Task.Run(() =>
                {
                    var graphics = Graphics.Installed(Graphics.Parse(json), game);
                    if (!running) Recover(current, game, json, graphics, backup);
                    var p = PlanUpdate(current, game, json, graphics, repair ? ShowFullCheck(false) : null, !repair);
                    if (repair) GameReset.CheckLinks(game, p.Download.Select(f => f.Target));
                    return p;
                });
                Get<Button>("StopUpdate").Visibility = Visibility.Collapsed;
                if (current == project && !repair) ShowPlan(plan, game, true);
                var kept = plan.Kept.Count == 0 ? "" : L.T(" Изменённые настройки (") + plan.Kept.Count + L.T(") не тронуты: ") + Names(plan.Kept) + ".";
                if (plan.Download.Count == 0)
                {
                    updateBar.Visibility = Visibility.Collapsed;
                    if (repair) filesState.Text = L.T("Все файлы игры целы, проверено: ") + plan.Checked + "." + kept;
                    Say(repair ? L.T("Чинить нечего, все файлы игры целы. Если игра всё равно не работает, дело может быть в скриптах или модах: их убирает «Сбросить игру».") : L.T("Обновлять нечего, игра свежая."));
                    return;
                }

                var missing = await Task.Run(() => plan.Unique.Where(f => !GameUpdate.IsStaged(stage, f)).ToList());
                var size = missing.Sum(f => f.Size);
                var files = UpdateFiles.Of(plan, game, repair);
                var absent = files.Count(f => f.OldSize < 0);
                var fresh = files.Count(f => f.Kind == ChangeKind.New);
                if (!ConfirmFiles((repair ? L.T("Починить игру ") + current.Title + L.T("?\n\nПапка: ") + game + (beside ? "" : L.T("\nЭта игра лежит не в папке лаунчера, изменится именно она.")) +
                        L.T("\n\nОтличается от официальных: ") + (plan.Download.Count - absent) + L.T(", не хватает: ") + absent + ". " : L.T("Обновить портативную игру?\n\nФайлов: ") + plan.Download.Count + (fresh > 0 ? L.T(", из них новых: ") + fresh : "") + ". ") +
                    (size > 0 ? L.T("Скачать с сервера ") + current.Title + ": " + Megabytes(size) + L.T(" МБ.") : L.T("Всё уже скачано.")) +
                    L.T("\nВаши скрипты и настройки не изменятся.") +
                    (plan.Own.Count > 0 ? "\n\n" + (repair ? L.T("Эти файлы повреждены или изменены вами: ") : L.T("Эти файлы вы, похоже, меняли сами: ")) + Names(plan.Own.Select(f => f.Target)) + L.T(". Они заменятся официальными, а копии останутся в папке ") + GameUpdate.BackupFolder + "." : ""), files)) { Say(repair ? L.T("Игра не менялась.") : L.T("Игра не обновлялась.")); return; }
                await DownloadFilesAsync(missing, current, stage, repair ? L.T("Скачиваю файлы: ") : L.T("Скачиваю обновление: "));
                if (Launch.IsGameRunning()) { Note(repair ? L.T("Файлы скачаны. Закройте игру и нажмите «Починить игру» ещё раз.") : L.T("Обновление скачано. Закройте игру и нажмите «Обновить игру» ещё раз.")); return; }

                stopUpdate = false;
                installing = true;
                Say(repair ? L.T("Заменяю файлы...") : L.T("Устанавливаю обновление..."));
                await Task.Run(() => Install(current, game, installed => GameUpdate.Install(plan, game, stage, backup, installed)));
                updateBar.Visibility = Visibility.Collapsed;
                if (current == project) filesState.Text = (repair ? L.T("Файлы игры целы") : L.T("Портативная игра обновлена")) + L.T(", проверено файлов: ") + plan.Checked + "." + (repair ? kept : "");
                Note((repair ? L.T("Игра починена, заменено файлов: ") : L.T("Игра обновлена, файлов: ")) + plan.Download.Count + "." + (plan.Own.Count > 0 ? L.T(" Копии прежних файлов лежат в папке ") + GameUpdate.BackupFolder + "." : ""));
            }
            catch (Exception e)
            {
                Tell(!stopUpdate, stopUpdate ? (repair ? L.T("Починка остановлена, игра не изменилась.") : L.T("Обновление остановлено.")) + L.T(" Скачанные файлы сохранены, можно продолжить позже.")
                    : L.T("Не удалось ") + (repair ? L.T("починить") : L.T("обновить")) + L.T(" игру: ") + Reason(e) + ".");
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
            if (checking) { Say(L.T("Подождите, идёт проверка файлов.")); return; }
            if (mods != null && mods.Working) { Say(L.T("Подождите, в разделе «Моды» ещё идёт установка.")); return; }
            var current = project;
            var game = GameFolder;
            if (game == null || WithoutScriptsNow()) return;
            if (Launch.IsGameRunning()) { Say(L.T("Сначала закройте игру, потом нажмите «Сбросить игру».")); return; }
            var stage = Path.Combine(folder, GameUpdate.StageFolder, current.Id);
            var backup = NewBackup();
            Busy(true);
            resetting = true;
            stopUpdate = false;
            ShowMods(); // в этом разделе можно было бы менять те же файлы
            try
            {
                if (filesLock == null) throw new IOException(L.T("файлы игры сейчас меняет другая копия лаунчера"));
                Say(L.T("Получаю список файлов..."));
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
                if (plan.Empty) { Say(L.T("Сбрасывать нечего, игра и так чистая.")); return; }

                Say(L.T("Проверьте список перед сбросом."));
                var answer = AskReset(plan);
                if (answer == null) { Say(L.T("Игра не менялась.")); return; }
                var settingsToo = answer == true;
                var files = plan.Files(settingsToo);
                var remove = plan.Remove(settingsToo);
                if (files.Download.Count + remove.Count == 0) { Say(L.T("Сбрасывать нечего.")); return; }

                var missing = await Task.Run(() => files.Unique.Where(f => !GameUpdate.IsStaged(stage, f)).ToList());
                await DownloadFilesAsync(missing, current, stage, L.T("Скачиваю официальные файлы: "));
                if (Launch.IsGameRunning()) { Note(L.T("Игра запущена, сброс не начат. Закройте её и нажмите «Сбросить игру» ещё раз.")); return; }
                // На другой диск файлы не переносятся, а копируются, и им нужно место.
                var size = remove.Sum(e => e.Size) + files.Own.Sum(f => new FileInfo(Path.Combine(game, f.Target)).Length);
                var free = FreeSpace(folder);
                if (!Path.GetPathRoot(Path.GetFullPath(game)).Equals(Path.GetPathRoot(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase) && free >= 0 && free < size + 200000000)
                    throw new IOException(L.T("для резервной копии на диске лаунчера нужно ") + Megabytes(size + 200000000) + L.T(" МБ"));

                stopUpdate = false;
                installing = true;
                Say(L.T("Сбрасываю игру..."));
                await Task.Run(() => Install(current, game, installed => GameReset.Run(plan, settingsToo, stage, backup, installed)));
                updateBar.Visibility = Visibility.Collapsed;
                if (current == project) filesState.Text = L.T("Игра сброшена, проверено файлов: ") + plan.Update.Checked + ".";
                Note(L.T("Игра сброшена. Убрано файлов: ") + remove.Count + L.T(", скачано: ") + files.Download.Count + "." +
                    (Directory.Exists(backup) ? L.T(" Чтобы вернуть прежние, скопируйте содержимое папки ") + backup + L.T(" обратно в папку игры.") : ""));
            }
            catch (Exception e)
            {
                Tell(!stopUpdate, stopUpdate ? L.T("Сброс остановлен, игра не изменилась.") : L.T("Не удалось сбросить игру: ") + Reason(e) + ".");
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
            if (free >= 0 && free < size - ready + 200000000) throw new IOException(L.T("на диске не хватает места, нужно ") + Megabytes(size - ready + 200000000) + L.T(" МБ"));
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
            if (checking) { Say(L.T("Подождите, идёт проверка файлов.")); return; }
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
                Say(L.T("Получаю список файлов..."));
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
                if (!plan.Download.Any(f => f.Target.Equals(Launch.GameExe, StringComparison.OrdinalIgnoreCase))) throw new IOException(L.T("в списке файлов нет ") + Launch.GameExe);
                var size = missing.Sum(f => f.Size) - ready;
                var problem = Portable.WhyNot(folder, RegisteredDocuments);
                if (!Confirm(L.T("Скачать игру ") + current.Title + "?\n\n" + (size > 0 ? L.T("Размер: ") + Megabytes(size) + L.T(" МБ") + (size < plan.Size ? L.T(", остальное уже скачано") : "") + L.T(", с официального сервера проекта.") : L.T("Всё уже скачано, осталось установить.")) +
                    L.T("\nИгра встанет в папку ") + target + L.T(". Загрузку можно остановить и продолжить позже.") +
                    (!scripts ? L.T("\n\nБез MoonLoader. Если понадобятся скрипты .lua, его можно поставить позже в разделе «Моды».") : move ? L.T("\n\nMoonLoader со скриптами и настройками будет скопирован из ") + other + "." : L.T("\n\nMoonLoader с библиотеками скачается с того же сервера, около 30 МБ. Скрипты получают доступ к игре и вашему паролю.")) +
                    (other == null ? "" : L.T("\n\nИгра в ") + other + L.T(" не изменится, но лаунчер будет запускать новую.")) +
                    (problem == null ? "" : L.T("\n\nПортативный режим здесь не заработает: ") + problem + "."))) { Say(L.T("Игра не скачивалась.")); return; }

                await DownloadFilesAsync(missing, current, stage, L.T("Скачиваю игру: "));
                installing = true;
                Say(L.T("Проверяю скачанное и устанавливаю игру..."));
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(target);
                    var installed = GameUpdate.LoadInstalled(known);
                    GameUpdate.Install(plan, target, stage, Path.Combine(folder, GameUpdate.BackupFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss")), installed);
                    GameUpdate.SaveInstalled(known, installed);
                });
                done = true;
                KeepBuilds(current, other, target, null);
                settings.GameFolders[current.Id] = Portable.ToSaved(target, folder);
                Save();
                var note = "";
                if (scripts)
                    try
                    {
                        Say(L.T("Ставлю MoonLoader..."));
                        if (move) await Task.Run(() => MoonLoader.CopyFrom(other, target));
                        else note = await SetUpMoonLoaderAsync(current, target, Path.Combine(folder, MoonLoader.StoreFolder),
                            state => Window.Dispatcher.BeginInvoke(new Action(() => { if (installing) Say(L.T("Скачиваю MoonLoader: ") + state); })));
                        note = " MoonLoader " + (move ? L.T("перенесён.") : L.T("установлен.")) + note;
                    }
                    catch (Exception e) { note = L.T(" MoonLoader поставить не удалось: ") + Reason(e) + "."; }
                Note(L.T("Игра ") + current.Title + L.T(" установлена, файлов: ") + plan.Download.Count + "." + note);
            }
            catch (Exception e)
            {
                Tell(!stopUpdate, stopUpdate ? L.T("Загрузка остановлена. Скачанное сохранено, нажмите «Скачать игру», чтобы продолжить.") : L.T("Не удалось установить игру: ") + Reason(e) + L.T(". Скачанное сохранено, можно продолжить."));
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
                if (manual) Say(L.T("Проверяю, нет ли новой версии лаунчера..."));
                var source = Releases;
                var fresh = await Task.Run(() => SelfUpdate.FindAsync(source, LauncherVersion));
                if (fresh == null)
                {
                    launcherBar.Visibility = Visibility.Collapsed;
                    if (manual) Say(L.T("У вас последняя версия лаунчера, ") + LauncherVersion + ".");
                    return;
                }
                release = fresh;
                if (!manual && settings.HiddenLauncher == fresh.Version.ToString()) return;
                Get<TextBlock>("LauncherText").Text = L.T("Вышла новая версия лаунчера: ") + fresh.Version + L.T(", у вас ") + LauncherVersion + L.T(". Обновление скачается с GitHub, ") +
                    (fresh.Size / 1e6).ToString("0.0") + L.T(" МБ, и лаунчер перезапустится. Игра и настройки не изменятся.");
                launcherBar.Visibility = Visibility.Visible;
                if (manual) Say(L.T("Есть новая версия лаунчера."));
            }
            catch (Exception e)
            {
                if (manual) Fail(L.T("Не удалось проверить обновления лаунчера: ") + (e is System.Net.Http.HttpRequestException ? L.T("страница выпусков на GitHub недоступна") : Reason(e)) + ".");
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
            if (checking) { Say(L.T("Подождите, идёт проверка файлов.")); return; }
            if (mods != null && mods.Working) { Say(L.T("Подождите, в разделе «Моды» ещё идёт установка.")); return; }
            var exe = Assembly.GetExecutingAssembly().Location;
            var source = Releases;
            var fresh = release;
            var done = false;
            Busy(true);
            try
            {
                Say(L.T("Скачиваю новую версию лаунчера..."));
                await Task.Run(() => SelfUpdate.CheckFolder(exe));
                if (filesLock == null) throw new IOException(L.T("файлы сейчас меняет другая копия лаунчера"));
                await Task.Run(() => SelfUpdate.DownloadAsync(source, fresh, exe));
                Say(L.T("Запускаю новую версию..."));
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
                Fail(L.T("Не удалось обновить лаунчер: ") + (e is UnauthorizedAccessException ? L.T("нет прав на запись в папку лаунчера. Перенесите его в обычную папку или скачайте новую версию кнопкой «Что нового»") : Reason(e)) + L.T(". Работает прежняя версия."));
            }
            finally
            {
                installing = false;
                Window.IsEnabled = true;
                Busy(false);
            }
            if (done) Window.Close();
        }

        private void ReportProblem()
        {
            var names = settings.Nicks.Concat(new[] { settings.Nick, nick.Text.Trim() }).ToList();
            var details = ProblemReport.Details(LauncherVersion.ToString(), project.Title, Portable.IsBeside(GameFolder, folder), lastNote,
                crash == null ? "" : crash.ToText(LauncherVersion.ToString(), names), LauncherLog.Last(folder), names);
            ReportWindow.Create(details, names, Window, Window.Resources, url => { using (System.Diagnostics.Process.Start(url)) { } }).ShowDialog();
        }

        private void OpenReleasePage()
        {
            try { using (System.Diagnostics.Process.Start(release.Page)) { } }
            catch (Exception) { Fail(L.T("Не удалось открыть браузер. Страница выпуска: ") + release.Page); }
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
                Say(L.T("Проверяю файлы графики..."));
                var list = game == null ? null : await FileList.LoadAsync(current.FilesUrl, FileList.SavedPath(folder, current));
                var files = list == null ? new List<GraphicsFile>() : Graphics.Parse(list.Json);
                // У проекта может не быть вариантов файлов, тогда меняется только параметр запуска.
                if (files.Count > 0 && await Task.Run(() => Graphics.Installed(files, game)) != tag)
                {
                    if (Launch.IsGameRunning()) throw new IOException(L.T("сначала закройте игру"));
                    var missing = await Task.Run(() => Graphics.ToDownload(files, tag, game, store));
                    var size = missing.Sum(f => f.Size);
                    if (size > 0)
                    {
                        if (list.Saved) throw new IOException(L.T("нет связи с сервером, а нужные файлы ещё не скачаны"));
                        if (!Confirm(L.T("Скачать ") + (on ? L.T("новую") : L.T("старую")) + L.T(" графику с сервера ") + current.Title + L.T("? Размер: ") + Megabytes(size) + L.T(" МБ."))) { Say(L.T("Графика не изменилась.")); return; }
                        var shown = -1L;
                        await Graphics.DownloadAsync(missing, current.DownloadUrl, store, n =>
                        {
                            var mb = Megabytes(n);
                            if (mb == shown) return;
                            shown = mb;
                            Window.Dispatcher.BeginInvoke(new Action(() => { if (switching) Say(L.T("Скачиваю графику: ") + mb + L.T(" из ") + Megabytes(size) + L.T(" МБ")); }));
                        });
                        if (Launch.IsGameRunning()) throw new IOException(L.T("игра запущена. Файлы уже скачаны, закройте игру и переключите ещё раз"));
                    }
                    await Task.Run(() => Graphics.Install(files, tag, game, store));
                }
                settings.Options[Graphics.Flag] = on;
                Save();
                done = true;
                Say((on ? L.T("Новая графика включена.") : L.T("Старая графика включена.")) + (list != null && list.Saved ? L.T(" Сервер не ответил, использован сохранённый список файлов.") : ""));
            }
            catch (Exception e)
            {
                Fail(L.T("Не удалось сменить графику: ") + Reason(e) + ".");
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
            graphicsBox.IsEnabled = PlayEnabled = modernBox.IsEnabled = !on;
            checkFiles.IsEnabled = !on && GameFolder != null;
            ShowUpdateButtons();
            ShowBuilds();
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
                if (game == null) throw new IOException(L.T("не найдена папка с игрой"));
                if (Launch.IsGameRunning()) throw new IOException(L.T("сначала закройте игру"));
                if (on)
                {
                    var ready = await Task.Run(() => ModernCore.IsDownloaded(release, store));
                    if (!Confirm(L.T("Включить ModernCore ") + release.Version + L.T("?\n\nЭто сторонний плагин в бета-версии. Игра может вылетать, текстуры могут пропадать, а античит сервера может его не принять. ") +
                        L.T("Плагин получает те же права, что и игра.\n\n") + (ready ? L.T("Плагин уже скачан.") : L.T("Лаунчер скачает его с GitHub, около ") + Megabytes(release.Size) + L.T(" МБ.")))) { Say(L.T("ModernCore не включён.")); return; }
                    if (!ready)
                    {
                        Say(L.T("Скачиваю ModernCore..."));
                        await ModernCore.DownloadAsync(release, store);
                        if (Launch.IsGameRunning()) throw new IOException(L.T("игра запущена. Плагин уже скачан, закройте игру и включите ещё раз"));
                    }
                    await Task.Run(() => ModernCore.Enable(release, game, store));
                    Say(L.T("ModernCore включён, автоматическая отправка данных отключена. Его настройки открываются в игре клавишей F12."));
                }
                else
                {
                    await Task.Run(() => ModernCore.Disable(release, game, store));
                    Say(L.T("ModernCore выключен и убран из игры. Его настройки остались в ModernCore.ini."));
                }
            }
            catch (Exception e)
            {
                Fail(L.T("Не удалось ") + (on ? L.T("включить") : L.T("выключить")) + " ModernCore: " + Reason(e) + ".");
            }
            finally { Busy(false); } // переключатель снова покажет то, что на самом деле лежит в игре
        }

        /// <summary>Причина ошибки простыми словами.</summary>
        internal static string Reason(Exception e)
        {
            if (e is TaskCanceledException) return L.T("сервер не ответил");
            if (e is System.Net.Http.HttpRequestException) return L.T("не получилось скачать с сервера, проверьте интернет");
            if (e is UnauthorizedAccessException) return L.T("нет прав на запись в нужную папку");
            var code = e.HResult & 0xFFFF; // коды ошибок Windows
            if (e is IOException && (code == 32 || code == 33)) return L.T("файл занят другой программой, закройте игру и официальный лаунчер");
            if (e is IOException && (code == 39 || code == 112)) return L.T("на диске не хватает места");
            return e.GetBaseException().Message.TrimEnd('.');
        }

        private static long Megabytes(long bytes) { return (bytes + 999999) / 1000000; }

        // ---------- Запуск ----------

        /// <summary>Проверяет, что всё заполнено, и возвращает параметры запуска или null.</summary>
        private string Arguments(out string game, out Server server)
        {
            game = GameFolder;
            server = ChosenServer;
            if (!Launch.IsValidNick(settings.Nick))
            {
                ShowNick();
                FocusNick();
                Say(L.T("Введите ник."));
                return null;
            }
            if (server == null) { Say(L.T("Выберите сервер в списке.")); return null; }
            if (found == null) { Say(L.T("Подождите, ищу игру на дисках.")); return null; }
            if (game != null && !Launch.HasGame(game)) game = null; // папку успели убрать
            if (game == null) { Fail(L.T("Не найдена папка с игрой. Нажмите «Скачать игру» или укажите ") + Launch.GameExe + L.T(" в разделе «Файлы игры».")); return null; }
            var wrong = ExtraArguments.Error(settings.ExtraArguments);
            if (wrong != null)
            {
                GoTo("Game");
                extra.BringIntoView();
                extra.Focus();
                Say(L.T("Исправьте «Свои параметры»: ") + wrong + ".");
                return null;
            }
            return Launch.BuildArguments(project, server, settings);
        }

        /// <param name="noScripts">Один раз без MoonLoader, см. NoScripts.cs.</param>
        private async void Play(bool noScripts = false)
        {
            if (switching) { Say(L.T("Подождите, меняются файлы игры.")); return; } // двойной щелчок по серверу
            string game; Server server;
            var args = Arguments(out game, out server);
            if (args == null) return;
            if (noScripts && Launch.IsGameRunning()) { Say(L.T("Сначала закройте игру, потом нажмите «Запустить без скриптов».")); return; }
            if (Launch.IsGameRunning() && !AskView.Ask(Window, Window.Resources, L.T("Игра уже запущена. Запустить ещё одну копию?"), false)) return;
            try
            {
                var start = GameStart.Prepare(project, server, settings, game, folder, RegisteredDocuments, Documents, Confirm);
                if (start == null) { Say(L.T("Игра не запущена.")); return; }
                PlayEnabled = false;
                crashBar.Visibility = Visibility.Collapsed;
                var process = await Task.Run(() => start.Run(folder, noScripts));
                if (noScripts) RestoreScripts(process == null ? null : GameProcess.Open(process.Id));
                Watch(start.Record, process);
                RememberNick();
                Tell(start.CasingProblem != null, L.T("Игра запускается") + (noScripts ? L.T(" без скриптов") : "") + ": " + server.Name + L.T(", ник ") + settings.Nick + "." + (start.Dlls.Count > 0 ? L.T(" Загружено DLL: ") + start.Dlls.Count + "." : "") + (start.CasingProblem == null ? "" : L.T(" Гильзу поменять не удалось: ") + start.CasingProblem + "."));
                if (settings.CloseAfterStart)
                {
                    if (settings.KeepWindow) Window.WindowState = WindowState.Minimized; // закрытый лаунчер не сможет следить за окном игры
                    else Window.Close();
                }
            }
            catch (Exception e) { Fail(L.T("Не удалось запустить игру: ") + (PcCheck.StartProblem(e) ?? e.Message.TrimEnd('.')) + "."); }
            finally { PlayEnabled = true; ShowMods(); } // без скриптов раздел «Моды» показал бы, что MoonLoader не установлен
        }

        // ---------- Вылеты ----------

        /// <summary>Возвращает MoonLoader после запуска без скриптов. Лаунчер не завершится, пока это не сделано.</summary>
        internal static Task Restoring = Task.FromResult(true);

        private bool WithoutScriptsNow()
        {
            if (!NoScripts.IsPending(folder)) return false;
            Say(L.T("Игра запущена без скриптов. Подождите, пока MoonLoader вернётся на место, обычно это около минуты."));
            return true;
        }

        private async void RestoreScripts(GameProcess process)
        {
            var restoring = Task.Run(() => { using (process) return NoScripts.WaitAndRestore(folder, process); });
            Restoring = restoring;
            var done = await restoring;
            if (discarded) return;
            Tell(!done, done ? L.T("MoonLoader снова на месте, в следующий раз игра запустится со скриптами.") : L.T("Вернуть MoonLoader пока не удалось. Лаунчер попробует ещё раз при следующем запуске."));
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
            if (report.Kind == EndKind.Unclear) Note(L.T("Игру закрыли принудительно, или она вылетела: точно сказать нельзя."));
            else if (report.Kind == EndKind.Normal) { if (run.NoScripts && process != null) Note(L.T("Без скриптов игра закрылась как обычно. Если со скриптами она вылетает, включайте их по одному в разделе «Моды».")); }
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
            if (crash.Project != project.Title) { Say(L.T("Вылетела игра ") + crash.Project + L.T(". Сначала выберите её слева вверху.")); return; }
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
            if (crash.Project != project.Title) { Say(L.T("Вылетела игра ") + crash.Project + L.T(". Сначала выберите её слева вверху.")); return; }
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
                Say(L.T("Ярлык «{0}» создан на рабочем столе. Он сразу запускает игру с настройками лаунчера.", name));
            }
            catch (Exception e) { Fail(L.T("Не удалось создать ярлык: ") + e.Message); }
        }

        private void CopyCommand()
        {
            string game; Server server;
            var args = Arguments(out game, out server);
            if (args == null) return;
            try
            {
                Clipboard.SetText("\"" + Path.Combine(game, Launch.GameExe) + "\" " + args);
                Say(L.T("Команда запуска скопирована: ") + args);
            }
            catch (COMException) { Say(L.T("Буфер обмена занят другой программой, попробуйте ещё раз.")); }
        }

        // ---------- Язык ----------

        private void WireLanguage()
        {
            RadioButton russian = Get<RadioButton>("Russian"), english = Get<RadioButton>("English");
            (L.IsEnglish ? english : russian).IsChecked = true;
            russian.Checked += (s, e) => ChangeLanguage(L.Russian);
            english.Checked += (s, e) => ChangeLanguage(L.English);
        }

        /// <summary>Открывает окно заново на другом языке. Пока идёт работа с файлами, язык не меняется.</summary>
        private void ChangeLanguage(string language)
        {
            if (language == L.Language) return;
            var why = switching || checking ? L.T("Подождите, идёт работа с файлами игры. Потом язык можно будет сменить.")
                : mods != null && mods.Working ? L.T("Подождите, в разделе «Моды» ещё идёт установка.")
                : NoScripts.IsPending(folder) ? L.T("Игра запущена без скриптов. Подождите, пока MoonLoader вернётся на место, обычно это около минуты.") : null;
            if (why != null)
            {
                Get<RadioButton>(L.IsEnglish ? "English" : "Russian").IsChecked = true;
                Say(why);
                return;
            }
            settings.Language = L.Language = language;
            Save();
            discarded = true; // дальше настройки ведёт новое окно
            if (ResetDone != null) ResetDone();
        }

        // ---------- Мелочи ----------

        /// <summary>Удаляет только settings.json лаунчера.</summary>
        public void Reset()
        {
            if (switching) { Say(L.T("Подождите, меняются файлы игры.")); return; }
            try { File.Delete(settingsPath); }
            catch (Exception e) { Fail(L.T("Не удалось удалить настройки: ") + e.Message); return; }
            discarded = true; // старое окно больше ничего не сохраняет
            if (ResetDone != null) ResetDone();
        }

        private void Save()
        {
            if (discarded) return;
            try { settings.Save(settingsPath); }
            catch (Exception e) { Fail(L.T("Не удалось сохранить настройки: ") + e.Message); }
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
