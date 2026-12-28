// Шапка главного окна: выбранный сервер, ник, «Играть», меню под ником и метки на вкладках.
// Здесь же список серверов в три колонки, очередь сообщений и строка с результатом внизу.
// Рисунок в шапке делает LookView.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OpenLauncher
{
    /// <summary>
    /// Раскладка серверов: сверху избранные крупнее, слева направо, под ними остальные тремя колонками сверху вниз.
    /// Между ними оставлено место для заголовков, сами заголовки лежат в MainWindow.xaml.
    /// </summary>
    public sealed class ServerPanel : Panel
    {
        public const double Head = 24, Big = 44, Small = 30, Between = 8;
        /// <summary>Избранных нет, и вместо них показана подсказка.</summary>
        public static bool Tip;

        public static double Gap(double width) { return width < 980 ? 16 : 24; }
        public static double RestTop(int favorites) { return favorites > 0 ? Head + (favorites + 2) / 3 * Big + Between : Tip ? Head : 0; }

        private static bool IsBig(UIElement e)
        {
            var item = e as ListBoxItem;
            var server = item == null ? null : item.Content as Server;
            return server != null && server.Favorite;
        }

        protected override Size MeasureOverride(Size available)
        {
            var width = double.IsInfinity(available.Width) ? 1000 : available.Width;
            var column = Math.Max(0, (width - 2 * Gap(width)) / 3);
            var big = 0;
            foreach (UIElement e in InternalChildren)
            {
                var isBig = IsBig(e);
                if (isBig) big++;
                e.Measure(new Size(column, isBig ? Big : Small));
            }
            var rest = InternalChildren.Count - big;
            return new Size(width, RestTop(big) + (rest > 0 ? Head + (rest + 2) / 3 * Small : 0) + Between);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double gap = Gap(size.Width), column = Math.Max(0, (size.Width - 2 * gap) / 3);
            var all = InternalChildren.Cast<UIElement>().ToList();
            var big = all.Where(IsBig).ToList();
            for (var i = 0; i < big.Count; i++) big[i].Arrange(new Rect(i % 3 * (column + gap), Head + i / 3 * Big, column, Big));
            var rest = all.Except(big).ToList();
            var rows = Math.Max(1, (rest.Count + 2) / 3);
            var top = RestTop(big.Count) + Head;
            for (var i = 0; i < rest.Count; i++) rest[i].Arrange(new Rect(i / rows * (column + gap), top + i % rows * Small, column, Small));
            return size;
        }
    }

    /// <summary>Показывает одно из видимых сообщений, сначала самое важное. Остальные ждут, к ним ведёт кнопка под сообщением.</summary>
    public sealed class OneNotice : Panel
    {
        private const double Below = 6; // просвет до раздела

        /// <summary>Сколько сообщений сейчас есть. Вызывается, когда число меняется.</summary>
        public event Action<int> Counted;
        private int count = -1, skip;

        public OneNotice() { ClipToBounds = true; }

        public void Next() { skip++; InvalidateMeasure(); }

        private List<UIElement> Waiting { get { return InternalChildren.Cast<UIElement>().Where(e => e.Visibility == Visibility.Visible).ToList(); } }
        private UIElement First { get { var all = Waiting; return all.Count == 0 ? null : all[skip % all.Count]; } }

        protected override Size MeasureOverride(Size available)
        {
            var now = Waiting.Count;
            if (now != count)
            {
                skip = 0; // появилось или исчезло сообщение: снова сначала самое важное
                count = now;
                if (Counted != null) Dispatcher.BeginInvoke(new Action(() => Counted(now)));
            }
            var first = First;
            foreach (UIElement e in InternalChildren)
            {
                KeyboardNavigation.SetTabNavigation(e, e == first ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
                e.Measure(e == first ? available : new Size(0, 0));
            }
            return first == null ? new Size(0, 0) : new Size(first.DesiredSize.Width, first.DesiredSize.Height + Below);
        }

        protected override Size ArrangeOverride(Size size)
        {
            var first = First;
            // Ждущие сообщения стоят за краем, а не друг на друге.
            foreach (UIElement e in InternalChildren) e.Arrange(e == first ? new Rect(0, 0, size.Width, Math.Max(0, size.Height - Below)) : new Rect(-20000, 0, 0, 0));
            return size;
        }
    }

    public sealed partial class MainView
    {
        private readonly DispatcherTimer toastTimer = new DispatcherTimer();
        private Popup menu;
        private DateTime menuClosed;
        private bool full = true, narrow, syncingNick, keepPlace, toastStays;
        private double toastLeft;                        // сколько секунд ещё показывать строку результата
        private string buildName = "";                   // выбранная сборка, пусто, если она одна

        private void WireBand()
        {
            menu = Get<Popup>("Menu");
            menu.Closed += (s, e) => menuClosed = DateTime.UtcNow;
            menu.Opened += (s, e) =>
            {
                // Поле с ником есть только в меню сложенной шапки, а в полной фокус получает первый сохранённый ник.
                Window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!full) { Get<TextBox>("NickMini").Focus(); Get<TextBox>("NickMini").SelectAll(); }
                    else FocusSavedNick();
                }), DispatcherPriority.Input);
            };
            KeyEventHandler escape = (s, e) => { if (e.Key == System.Windows.Input.Key.Escape && menu.IsOpen) { CloseMenu(); e.Handled = true; } };
            Get<StackPanel>("MenuItems").PreviewKeyDown += escape;
            Window.PreviewKeyDown += escape; // если сохранённых ников ещё нет, фокус остаётся на кнопке
            KeyboardNavigation.SetTabNavigation(Get<StackPanel>("MenuItems"), KeyboardNavigationMode.Cycle);
            Get<Button>("NickMenu").Click += (s, e) => ToggleMenu();
            Get<Button>("Who").Click += (s, e) => ToggleMenu();

            var mini = Get<TextBox>("NickMini");
            mini.Text = settings.Nick;
            mini.TextChanged += (s, e) => { if (!syncingNick) nick.Text = mini.Text; };
            mini.LostKeyboardFocus += (s, e) => Save();
            mini.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; CloseMenu(); Play(); } };
            Get<Button>("PlayMini").Click += (s, e) => Play();
            Get<Button>("MenuShortcut").Click += (s, e) => { CloseMenu(); MakeShortcut(); };
            Get<Button>("MenuCopy").Click += (s, e) => { CloseMenu(); CopyCommand(); };
            Get<Button>("MenuServer").Click += (s, e) =>
            {
                menu.IsOpen = false;
                GoTo("Servers");
                Window.Dispatcher.BeginInvoke(new Action(() => FocusServer(true)), DispatcherPriority.Input);
            };

            // Несколько сообщений сразу закрыли бы список серверов, поэтому видно одно.
            var bars = Get<Grid>("NoticeList");
            var one = new OneNotice();
            foreach (var bar in bars.Children.Cast<UIElement>().ToList()) { bars.Children.Remove(bar); one.Children.Add(bar); }
            bars.Children.Add(one);
            var more = Get<Button>("MoreNotices");
            one.Counted += count => { more.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed; more.Content = L.T("Ещё сообщений: {0}. Показать следующее", count - 1); };
            more.Click += (s, e) => one.Next();

            list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(ServerPanel)));
            list.PreviewKeyDown += (s, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.None || list.Items.Count == 0) return;
                if (e.Key == System.Windows.Input.Key.F && list.SelectedItem is Server) { ToggleFavorite((Server)list.SelectedItem); FocusServer(true); }
                else if (e.Key == System.Windows.Input.Key.Home || e.Key == System.Windows.Input.Key.End) { list.SelectedIndex = e.Key == System.Windows.Input.Key.Home ? 0 : list.Items.Count - 1; FocusServer(true); }
                else return;
                e.Handled = true;
            };
            list.RequestBringIntoView += (s, e) => { if (keepPlace) e.Handled = true; };
            search.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape && search.Text.Length > 0) { search.Text = ""; e.Handled = true; }
                if (e.Key != System.Windows.Input.Key.Enter || search.Text.Trim().Length == 0) return;
                e.Handled = true; // иначе Enter сразу запустил бы игру на прежнем сервере
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            };

            toastTimer.Tick += (s, e) =>
            {
                // Время идёт, только пока лаунчер перед глазами: вернувшись из игры, вы увидите, чем всё кончилось.
                if (switching || checking || !Window.IsActive || Get<Border>("Toast").IsMouseOver) return;
                if ((toastLeft -= toastTimer.Interval.TotalSeconds) <= 0) HideToast();
            };
            toastTimer.Interval = TimeSpan.FromSeconds(.5);
            Get<Button>("HideStatus").Click += (s, e) => HideToast();
            Get<Border>("Toast").SizeChanged += (s, e) => PlaceToast();
            Get<Border>("Toast").IsVisibleChanged += (s, e) => PlaceToast();
            Get<Button>("StopUpdate").IsVisibleChanged += (s, e) => PlaceToast();
            Get<Border>("Band").SizeChanged += (s, e) => { if (e.WidthChanged) FitWidth(); };
        }

        // ---------- Меню под ником ----------

        private void ToggleMenu()
        {
            if (menu.IsOpen) { CloseMenu(); return; }
            // Щелчок по кнопке сначала закрывает открытое меню сам, и открывать его снова не нужно.
            if ((DateTime.UtcNow - menuClosed).TotalMilliseconds < 250) return;
            menu.PlacementTarget = Get<Border>(full ? "Plate" : "Mini");
            menu.HorizontalOffset = 0;
            Get<StackPanel>("MenuNick").Visibility = Get<StackPanel>("MenuMore").Visibility = full ? Visibility.Collapsed : Visibility.Visible;
            menu.IsOpen = true;
        }

        private void CloseMenu()
        {
            if (!menu.IsOpen) return;
            menu.IsOpen = false;
            Get<Button>(full ? "NickMenu" : "Who").Focus();
        }

        /// <summary>В строке меню сначала сам ник, потом крестик: иначе второй Enter удалил бы его.</summary>
        private void FocusSavedNick()
        {
            if (savedNicks.Children.Count > 0) ((DockPanel)savedNicks.Children[0]).Children[1].Focus();
        }

        /// <summary>Ставит курсор в поле с ником, где бы оно сейчас ни было.</summary>
        private void FocusNick()
        {
            if (full) { nick.Focus(); return; }
            menuClosed = DateTime.MinValue;
            if (!menu.IsOpen) ToggleMenu();
        }

        /// <param name="show">Прокрутить список к выбранному. Иначе список остаётся там, где его смотрят.</param>
        private void FocusServer(bool show)
        {
            list.UpdateLayout();
            var at = list.SelectedItem ?? (list.Items.Count > 0 ? list.Items[0] : null);
            var item = at == null ? null : list.ItemContainerGenerator.ContainerFromItem(at) as ListBoxItem;
            if (item == null) return;
            keepPlace = !show;
            item.Focus();
            keepPlace = false;
            if (show) item.BringIntoView();
        }

        // ---------- Что написано в шапке ----------

        /// <summary>Сервер, на котором запустится игра. Поиск его не сбрасывает, даже если в найденном его нет.</summary>
        private Server ChosenServer
        {
            get
            {
                int last;
                return list.SelectedItem as Server ?? (settings.LastServer.TryGetValue(project.Id, out last) ? servers.FirstOrDefault(s => s.Number == last) : null);
            }
        }

        /// <summary>Чего не хватает, чтобы играть с этим ником. null, если всё хорошо.</summary>
        private string NickProblem
        {
            get { return settings.Nick.Length == 0 ? L.T("Введите ник, чтобы играть") : Launch.IsValidNick(settings.Nick) ? null : L.T("3–20 символов: латинские буквы, цифры и\u00A0_"); }
        }

        private void ShowPlayText()
        {
            var s = ChosenServer;
            var name = Get<TextBlock>("ChosenName");
            name.Text = s == null ? L.T("Выберите сервер") : s.Name;
            name.FontSize = s == null ? 34 : narrow ? 42 : 46;
            Get<TextBlock>("ChosenNumber").Text = s == null ? "" : L.T("Сервер {0}", s.Number);
            Get<StackPanel>("Chosen").DataContext = s;
            Get<StackPanel>("ChosenState").Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("NoServer").Visibility = s == null ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("WhoServer").Text = s == null ? L.T("Сервер не выбран") : s.Name;
            // На узком окне рядом с вкладками помещается только число, слова остаются в подсказке.
            Get<TextBlock>("WhoQueue").Text = s == null ? "" : !narrow ? s.MarkText : s.Queue > 0 ? s.Queue.ToString() : "";
            Get<FrameworkElement>("WhoClock").Visibility = narrow && s != null && s.Queue > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Who").ToolTip = s == null || s.MarkText.Length == 0 ? null : s.Name + ", " + s.MarkText;
            Get<Button>("MenuServer").Content = s == null ? L.T("Выбрать сервер") : L.T("Выбрать другой сервер");
            ShowNick();
            ShowLook();
        }

        private void ShowNick()
        {
            var why = NickProblem;
            var empty = settings.Nick.Length == 0;
            var ready = why == null && ChosenServer != null;
            foreach (var b in new[] { play, Get<Button>("PlayMini") }) b.Tag = ready ? null : "wait";
            nickError.Visibility = why == null ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("Links").Visibility = why == null ? Visibility.Visible : Visibility.Collapsed;
            var text = Get<TextBlock>("NickErrorText");
            text.Text = why ?? "";
            text.Foreground = Brush(empty ? "#F1B44C" : "#FFB0A2");
            var who = Get<TextBlock>("WhoNick");
            who.Text = why == null ? settings.Nick + (buildName.Length > 0 ? " · " + buildName : "") : empty ? L.T("Введите ник") : L.T("Исправьте ник");
            who.FontWeight = why == null ? FontWeights.Normal : FontWeights.SemiBold;
            who.Foreground = why == null ? Brushes.White : Brush("#F1B44C");
            var under = Get<TextBlock>("MenuNickError");
            under.Text = why ?? "";
            var server = ChosenServer;
            AutomationName(Get<Button>("Who"), string.Join(", ", new[] { server == null ? L.T("Сервер не выбран") : server.FullName, why ?? settings.Nick, buildName.Length > 0 ? L.T("Сборка: {0}", buildName) : "" }.Where(x => x.Length > 0)));
            under.Visibility = under.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var n in new[] { "MakeShortcut", "CopyCommand", "MenuShortcut", "MenuCopy" }) Get<Button>(n).IsEnabled = ready;
            var mini = Get<TextBox>("NickMini");
            if (mini.Text == nick.Text) return;
            syncingNick = true;
            mini.Text = nick.Text;
            syncingNick = false;
        }

        private bool PlayEnabled { set { play.IsEnabled = Get<Button>("PlayMini").IsEnabled = value; } }

        private void ShowNicks()
        {
            savedNicks.Children.Clear();
            Get<TextBlock>("SavedHint").Text = settings.Nicks.Count == 0 ? L.T("Ник сохранится здесь после запуска игры") : L.T("Сохранённые ники");
            foreach (var n in settings.Nicks)
            {
                var value = n;
                var use = new Button { Content = n };
                use.SetResourceReference(FrameworkElement.StyleProperty, "Quiet");
                use.FontSize = 14;
                use.HorizontalContentAlignment = HorizontalAlignment.Left;
                use.TabIndex = 1;
                AutomationName(use, n); // иначе диктор пропустил бы подчёркивание
                use.Click += (s, e) => { nick.Text = value; Save(); CloseMenu(); };
                var remove = new Button { ToolTip = L.T("Убрать из списка"), Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M6 6L18 18 M18 6L6 18") } };
                ((FrameworkElement)remove.Content).SetResourceReference(FrameworkElement.StyleProperty, "Icon");
                remove.SetResourceReference(FrameworkElement.StyleProperty, "IconOnly");
                remove.TabIndex = 2;
                AutomationName(remove, L.T("Убрать ") + n);
                remove.Click += (s, e) => { settings.Nicks.Remove(value); Save(); ShowNicks(); if (settings.Nicks.Count == 0) CloseMenu(); else FocusSavedNick(); };
                DockPanel.SetDock(remove, Dock.Right);
                var row = new DockPanel { Children = { remove, use } };
                KeyboardNavigation.SetTabNavigation(row, KeyboardNavigationMode.Local);
                savedNicks.Children.Add(row);
            }
        }

        /// <summary>Метка на вкладке: число или «!». null убирает её.</summary>
        private void Badge(string page, string mark, string hint)
        {
            var tab = Get<RadioButton>("Nav" + page);
            tab.Tag = mark;
            System.Windows.Automation.AutomationProperties.SetHelpText(tab, mark == null ? "" : hint);
            if (mark != null) tab.ToolTip = hint; else tab.ClearValue(FrameworkElement.ToolTipProperty);
        }

        private void ShowBroken(int count) { Badge("Mods", count == 0 ? null : count.ToString(), L.T("Скриптов, которые не запустятся: {0}", count)); }

        // ---------- Размеры ----------

        private bool fitted;
        private double fittedGap;

        /// <summary>В «Серверах» шапка полная, в остальных разделах сложена. Вкладки при этом остаются на месте.</summary>
        private void FoldBand(bool open)
        {
            if (full == open) return;
            full = open;
            menu.IsOpen = false;
            var band = Get<Border>("Band");
            Get<Grid>("Hero").Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("Mini").Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            look.Fold(!open);
            var height = open ? Scenery.Full : Scenery.Small;
            var from = band.ActualHeight;
            band.BeginAnimation(FrameworkElement.HeightProperty, null);
            band.Height = height;
            if (settings.Animation && LookView.CanMove && Window.IsLoaded && from > 0)
                band.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(from, height, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }

        private void FitWidth()
        {
            var width = Get<Border>("Band").ActualWidth;
            if (width < 1) return;
            var gap = ServerPanel.Gap(width - 56);
            if (fitted && narrow == width < LookView.Narrow && gap == fittedGap) return; // при растягивании окна меняется каждый пиксель, а раскладка только здесь
            fitted = true;
            fittedGap = gap;
            narrow = width < LookView.Narrow;
            var side = narrow ? 20 : 28;
            Window.Resources["PagePad"] = new Thickness(side, 0, side, 0);
            Window.Resources["SideWidth"] = new GridLength(narrow ? 264 : 288);
            Window.Resources["ColumnGap"] = new GridLength(narrow ? 20 : 32);
            Get<StackPanel>("Nav").Margin = new Thickness(side, 0, 0, 0);
            Get<Grid>("Hero").Margin = new Thickness(side, 0, side, 0);
            Get<Border>("Mini").Margin = new Thickness(0, 10, side, 0);
            foreach (var p in Pages)
            {
                var tab = Get<RadioButton>("Nav" + p);
                tab.FontSize = narrow ? 13 : 14;
                tab.Padding = new Thickness(narrow ? 6 : 9, 0, narrow ? 6 : 9, 0);
            }
            foreach (var r in Get<StackPanel>("Projects").Children.OfType<RadioButton>()) r.Padding = new Thickness(narrow ? 7 : 10, 0, narrow ? 7 : 10, 0);
            Get<StackPanel>("Launch").Width = narrow ? 404 : 436;
            play.Width = narrow ? 160 : 176;
            Get<Button>("PlayMini").Width = narrow ? 98 : 128;
            list.Tag = narrow ? "narrow" : null;
            ShowListHeads();
            ShowPlayText();
        }

        // ---------- Заголовки списка ----------

        private void ShowListHeads()
        {
            var shown = list.Items.Cast<Server>().ToList();
            var favorites = shown.Count(s => s.Favorite);
            var searching = search.Text.Trim().Length > 0;
            Get<TextBlock>("FavoritesHead").Visibility = favorites > 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("FavoritesTip").Visibility = ServerPanel.Tip ? Visibility.Visible : Visibility.Collapsed;

            var head = Get<Grid>("RestHead");
            head.Children.Clear();
            head.ColumnDefinitions.Clear();
            head.Margin = new Thickness(0, ServerPanel.RestTop(favorites), 0, 0);
            var rest = shown.Count - favorites;
            var rows = Math.Max(1, (rest + 2) / 3);
            var gap = ServerPanel.Gap(Get<Border>("Band").ActualWidth - (narrow ? 40 : 56));
            for (var i = 0; i < 3; i++)
            {
                if (i > 0) head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                head.ColumnDefinitions.Add(new ColumnDefinition());
                if (i * rows >= rest) continue;
                var line = new DockPanel { Margin = new Thickness(8, 2, 8, 0), LastChildFill = false };
                Func<string, double, Dock, TextBlock> put = (text, width, dock) =>
                {
                    var t = new TextBlock { Text = text, FontSize = 13, Width = width, TextAlignment = dock == Dock.Right ? TextAlignment.Right : TextAlignment.Left };
                    t.SetResourceReference(TextBlock.ForegroundProperty, dock == Dock.Right ? "Muted" : "Ink");
                    DockPanel.SetDock(t, dock);
                    line.Children.Add(t);
                    return t;
                };
                put(L.T("игроки"), 52, Dock.Right);
                put(L.T("пинг, мс"), 62, Dock.Right);
                if (i == 0) put(favorites > 0 ? L.T("Остальные") : searching ? L.T("Нашлось") : L.T("Все серверы"), 150, Dock.Left).FontWeight = FontWeights.SemiBold;
                Grid.SetColumn(line, i * 2);
                head.Children.Add(line);
            }
        }

        // ---------- Строка результата ----------

        /// <summary>Говорит, что сделано или делается. Исчезает сама, когда её успели прочитать и работа закончилась.</summary>
        private void Say(string text) { Tell(false, text); }

        /// <summary>Говорит, что не получилось. Остаётся, пока её не закроют или не появится новое сообщение.</summary>
        private void Fail(string text) { Tell(true, text); }

        /// <summary>Важный итог: что вышло после долгой работы, где лежат файлы и что делать дальше. Тоже остаётся, пока не закроют.</summary>
        private void Note(string text) { Tell(true, text); }

        private void Tell(bool keep, string text)
        {
            if (keep) lastNote = text;
            toastStays = keep || text.Length > 170; // длинное за несколько секунд не прочитать
            status.Text = text;
            Get<Border>("Toast").Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            toastTimer.Stop();
            PlaceToast();
            if (toastStays) return;
            toastLeft = 4 + text.Length * .07;
            toastTimer.Start();
        }

        /// <summary>Короткое сообщение ложится поверх раздела. То, что останется надолго, получает своё место под ним и ничего не закрывает.</summary>
        private void PlaceToast()
        {
            var toast = Get<Border>("Toast");
            // Пока идёт загрузка, рядом «Остановить», и закрывать сообщение нельзя.
            Get<Button>("HideStatus").Visibility = Get<Button>("StopUpdate").Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            var own = toast.Visibility == Visibility.Visible && (toastStays || Get<Button>("StopUpdate").Visibility == Visibility.Visible);
            var buttons = Get<RadioButton>("NavMods").IsChecked == true || Get<RadioButton>("NavBuilds").IsChecked == true; // внизу этих разделов кнопки
            toast.Margin = new Thickness(28, 0, 28, own ? 12 : buttons ? 76 : 16);
            Get<Grid>("PagesPlace").Margin = new Thickness(0, 0, 0, own ? toast.ActualHeight + 20 : 0);
        }

        private void HideToast()
        {
            toastTimer.Stop();
            if (Get<Button>("StopUpdate").Visibility == Visibility.Visible) return; // кнопка «Остановить» должна оставаться под рукой
            Get<Border>("Toast").Visibility = Visibility.Collapsed;
        }
    }
}
