// Показывает цвета из Palette.cs: красит общие стили, рисует шапку и двигает в ней облака, волны и пятна света.
//
// Движение дешёвое намеренно: кадров не больше 20 в секунду, а когда идёт игра, окно свёрнуто или анимация выключена
// в Windows либо в настройках лаунчера, картинка стоит на месте.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace OpenLauncher
{
    public sealed class LookView
    {
        private const int Frames = 20;
        /// <summary>Окно уже этого считается узким: в шапке меньше места для текста.</summary>
        public const double Narrow = 1040;

        private readonly ResourceDictionary theme;
        private readonly Border band;
        private readonly Canvas art = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        private readonly GradientStop[] sky = { new GradientStop(Colors.Black, 0), new GradientStop(Colors.Black, .4), new GradientStop(Colors.Black, .61), new GradientStop(Colors.Black, .74) };
        private readonly Dictionary<string, SolidColorBrush> paint = new Dictionary<string, SolidColorBrush>();
        private readonly List<GradientStop> glow = new List<GradientStop>();
        private readonly List<AnimationClock> clocks = new List<AnimationClock>();
        private string drawn = "";
        private bool moving, small, rodina;
        private Look look;
        private double hour, load;

        private Canvas scene;                       // начало координат рисунка стоит в середине окна
        private Ellipse sun, halo;
        private UIElement stars, cloudLeft, cloudRight;
        private TranslateTransform level;

        /// <param name="panel">Шапка, фон которой рисуется здесь.</param>
        public LookView(ResourceDictionary resources, Border panel, Panel place)
        {
            theme = resources;
            band = panel;
            band.Background = new LinearGradientBrush(new GradientStopCollection(sky), new Point(0, 0), new Point(0, 1));
            place.Children.Insert(0, art);
            band.SizeChanged += (s, e) => { if (look != null) Arrange(false); };
        }

        /// <summary>Общие стили с начальными цветами. Окно, у которого есть хозяин, берёт словарь хозяина.</summary>
        public static ResourceDictionary LoadTheme(Look colors)
        {
            var d = (ResourceDictionary)XamlFile.Load("Theme.xaml");
            Fill(d, colors, false);
            return d;
        }

        public static Color ToColor(Rgb c)
        {
            return Color.FromRgb((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255));
        }

        /// <summary>Анимации разрешены в Windows, и видеокарта рисует их сама, а не процессор.</summary>
        public static bool CanMove { get { return SystemParameters.ClientAreaAnimation && RenderCapability.Tier >> 16 > 0; } }

        /// <summary>Цвета, которые сейчас на экране. По ним красятся заголовки всех окон.</summary>
        private static Look Current;

        private static Dictionary<string, Rgb> Brushes(Look c)
        {
            return new Dictionary<string, Rgb>
            {
                { "Bg", c.Bg }, { "Raised", c.Raised }, { "Control", c.Control }, { "ControlHover", c.ControlHover }, { "Field", c.Field }, { "Edge", c.Edge }, { "Popup", c.Popup },
                { "Selected", c.Selected }, { "Line", c.Line }, { "Track", c.Track }, { "Ink", c.Ink }, { "Muted", c.Muted }, { "Gauge", c.Gauge }, { "SwitchOff", c.SwitchOff },
                { "Accent", c.Accent }, { "AccentHover", c.AccentHover }, { "OnAccent", c.OnAccent }, { "Warn", c.Warn }, { "WarnLine", c.WarnLine }, { "WarnSoft", c.WarnSoft },
                { "Danger", c.Danger }, { "DangerSoft", c.DangerSoft }, { "Play", c.Play }, { "PlayHover", c.PlayHover }, { "OnPlay", c.OnPlay }
            };
        }

        private static void Fill(ResourceDictionary d, Look look, bool smooth)
        {
            Current = look;
            foreach (var c in Brushes(look))
            {
                var brush = d.Contains(c.Key) ? d[c.Key] as SolidColorBrush : null;
                if (brush == null || brush.IsFrozen) d[c.Key] = new SolidColorBrush(ToColor(c.Value));
                else Turn(brush, SolidColorBrush.ColorProperty, brush.Color, ToColor(c.Value), smooth);
            }
        }

        /// <summary>Меняет цвет сразу или плавно.</summary>
        private static void Turn(Animatable target, DependencyProperty property, Color from, Color to, bool smooth)
        {
            if (!smooth)
            {
                target.BeginAnimation(property, null);
                target.SetValue(property, to);
                return;
            }
            if (from == to) return;
            target.BeginAnimation(property, new ColorAnimation(to, TimeSpan.FromMilliseconds(450)));
        }

        /// <param name="fullness">Сколько занято на выбранном сервере, от 0 до 1.</param>
        /// <param name="forest">Чей пейзаж рисовать: скалы Arizona или лес Rodina.</param>
        public void Show(Look colors, double hourNow, double fullness, bool forest, bool smooth)
        {
            var first = look == null;
            look = colors; hour = hourNow; load = fullness; rodina = forest;
            Fill(theme, look, smooth);
            Draw();
            Arrange(smooth && !first);
        }

        /// <summary>С прошлого раза прошло столько, что небо пора перерисовать.</summary>
        public bool Drifted(double now) { return look != null && look.HasSky && Math.Abs(now - hour) > .05; }

        /// <summary>Сложенная шапка: полоска с вкладками и маленьким пейзажем.</summary>
        public void Fold(bool on)
        {
            if (small == on) return;
            small = on;
            if (look == null) return;
            Draw();
            Arrange(false);
        }

        /// <summary>Двигать картинку или остановить её на месте.</summary>
        public void Move(bool on)
        {
            moving = on;
            foreach (var c in clocks) if (on) c.Controller.Resume(); else c.Controller.Pause();
        }

        // ---------- Рисунок ----------

        private void Draw()
        {
            var kind = look.HasSky ? "sky" : look.Palette == Palettes.Load ? "tank" : "glow";
            var key = kind + (kind == "sky" ? "" + rodina + small : "");
            if (key == drawn) return;
            drawn = key;
            foreach (var c in clocks) c.Controller.Remove();
            clocks.Clear(); paint.Clear(); glow.Clear(); art.Children.Clear();
            scene = null; level = null; cloudLeft = cloudRight = null;
            if (kind == "sky") DrawSky();
            else if (kind == "tank") DrawTank();
            else DrawGlow();
            Move(moving);
        }

        private void DrawSky()
        {
            scene = new Canvas();
            stars = Add(scene, new Path { Data = small ? Scenery.StarsAbove : Scenery.Stars, Fill = Paint("Sun") });
            halo = Add(scene, new Ellipse());
            sun = Add(scene, new Ellipse { Fill = Paint("Sun") });
            if (!small)
            {
                cloudLeft = Add(scene, new Path { Data = Scenery.CloudLeft, Fill = Paint("Sun") });
                cloudRight = Add(scene, new Path { Data = Scenery.CloudRight, Fill = Paint("Sun") });
                Drift(cloudLeft, 14, 0, 40);
                Drift(cloudRight, -12, 0, 55);
            }
            foreach (var s in Scenery.Of(rodina, small))
            {
                var p = new Path { Data = s.Form, Opacity = s.Opacity };
                if (s.Line == 0) p.Fill = Paint(s.Paint);
                else { p.Stroke = Paint(s.Paint); p.StrokeThickness = s.Line; p.StrokeStartLineCap = p.StrokeEndLineCap = PenLineCap.Round; p.StrokeLineJoin = PenLineJoin.Round; }
                Add(scene, p);
            }
            Add(art, scene);
        }

        private void DrawTank()
        {
            level = new TranslateTransform(0, Scenery.Full);
            var tank = new Canvas { RenderTransform = level };
            var wave = "M-560 8q70 -14 140 0t140 0" + string.Concat(Enumerable.Repeat(" 140 0", 28)) + "V2600H-560Z";
            Drift(Add(tank, new Path { Data = Geometry.Parse(wave), Fill = Paint("Liquid"), Opacity = .45 }), 280, 0, 16, false);
            Drift(Add(tank, new Path { Data = Geometry.Parse(wave.Replace("-14", "-9")), Fill = Paint("Liquid") }), -280, 0, 11, false);
            Add(art, tank);
        }

        private void DrawGlow()
        {
            for (var i = 0; i < 2; i++)
            {
                var brush = new RadialGradientBrush();
                for (var k = 0; k < 2; k++) { var stop = new GradientStop(Colors.Transparent, k); glow.Add(stop); brush.GradientStops.Add(stop); }
                var e = Add(art, new Ellipse { Width = 760, Height = 420, Fill = brush });
                Drift(e, i == 0 ? 90 : -110, i == 0 ? 30 : -30, i == 0 ? 14 : 18);
            }
        }

        private static T Add<T>(Canvas where, T what) where T : UIElement
        {
            where.Children.Add(what);
            return what;
        }

        private SolidColorBrush Paint(string name)
        {
            SolidColorBrush brush;
            if (!paint.TryGetValue(name, out brush)) paint[name] = brush = new SolidColorBrush();
            return brush;
        }

        /// <summary>Медленное движение туда и обратно или по кругу.</summary>
        private void Drift(UIElement what, double dx, double dy, double seconds, bool back = true)
        {
            var t = new TranslateTransform();
            what.RenderTransform = t;
            foreach (var axis in new[] { new { Property = TranslateTransform.XProperty, To = dx }, new { Property = TranslateTransform.YProperty, To = dy } })
            {
                if (axis.To == 0) continue;
                var a = new DoubleAnimation(0, axis.To, TimeSpan.FromSeconds(seconds)) { AutoReverse = back, RepeatBehavior = RepeatBehavior.Forever };
                if (back) a.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
                Timeline.SetDesiredFrameRate(a, Frames);
                var clock = a.CreateClock();
                t.ApplyAnimationClock(axis.Property, clock);
                clocks.Add(clock);
            }
        }

        private static Rgb ColorOf(Look c, string name)
        {
            switch (name)
            {
                case "Far": return c.Far; case "Mid": return c.Mid; case "Near": return c.Near; case "Sun": return c.Sun;
                case "Sky2": return c.Sky2; case "Sky3": return c.Sky3; case "Liquid": return c.Liquid; default: return c.Bg;
            }
        }

        private static RadialGradientBrush Halo(Rgb c)
        {
            var color = ToColor(c);
            var b = new RadialGradientBrush(Color.FromArgb(140, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B));
            b.Freeze();
            return b;
        }

        /// <summary>Расставляет и красит то, что зависит от времени, загрузки и ширины окна.</summary>
        private void Arrange(bool smooth)
        {
            double w = Math.Max(1, band.ActualWidth), h = Math.Max(1, band.ActualHeight);
            art.Width = w; art.Height = h;
            // У сложенной шапки видна только верхняя, тёмная часть неба.
            var stops = small && look.HasSky ? new[] { look.Sky0, look.Sky1, look.Sky1, look.Sky1 } : new[] { look.Sky0, look.Sky1, look.Sky2, look.Sky3 };
            for (var i = 0; i < stops.Length; i++) Turn(sky[i], GradientStop.ColorProperty, sky[i].Color, ToColor(stops[i]), smooth);
            sky[1].Offset = small && look.HasSky ? 1 : .4;
            foreach (var p in paint) Turn(p.Value, SolidColorBrush.ColorProperty, p.Value.Color, ToColor(ColorOf(look, p.Key)), smooth);

            if (scene != null)
            {
                var narrow = w < Narrow;
                Canvas.SetLeft(scene, Math.Round(w / 2) + (narrow ? 35 : 0)); // на узком окне текст подходит ближе к середине
                var at = Scenery.Sun(hour, small);
                sun.Width = sun.Height = at[2] * 2;
                Canvas.SetLeft(sun, at[0] - at[2]); Canvas.SetTop(sun, at[1] - at[2]);
                var wide = small ? 34 : 66;
                halo.Width = halo.Height = wide * 2;
                Canvas.SetLeft(halo, at[0] - wide); Canvas.SetTop(halo, at[1] - wide);
                halo.Fill = Halo(look.Sun);
                sun.Visibility = halo.Visibility = small && narrow ? Visibility.Collapsed : Visibility.Visible;
                var dark = Scenery.Dark(hour);
                stars.Opacity = dark * .9;
                if (cloudLeft == null) return;
                cloudLeft.Opacity = cloudRight.Opacity = .6 - .48 * dark;
                cloudRight.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            }
            else if (level != null)
            {
                var y = h * (1 - load);
                if (smooth) level.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(900)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                else { level.BeginAnimation(TranslateTransform.YProperty, null); level.Y = y; }
            }
            else
            {
                Canvas.SetLeft(art.Children[0], w * .55); Canvas.SetTop(art.Children[0], -230);
                Canvas.SetLeft(art.Children[1], -180); Canvas.SetTop(art.Children[1], 20);
                for (var i = 0; i < 4; i++)
                {
                    var c = ToColor(i < 2 ? look.Glow1 : look.Glow2);
                    if (i % 2 == 1) c.A = 0;
                    Turn(glow[i], GradientStop.ColorProperty, glow[i].Color, c, smooth);
                }
            }
        }

        // ---------- Кисти для списка и выбора палитры ----------

        /// <summary>Полоска онлайна в списке серверов.</summary>
        public Brush BarFor(Server s, bool chosen)
        {
            if (look.Palette == Palettes.Load)
            {
                // Градиент рассчитан на полную полоску, а закрашенная часть показывает только своё начало.
                var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1 / Math.Max(.01, Palettes.Fullness(s)), 0) };
                foreach (var at in new[] { 0, .35, .7, 1 }) b.GradientStops.Add(new GradientStop(ToColor(Palettes.HeatBright(at, look.Light)), at));
                b.Freeze();
                return b;
            }
            if (s.Tight) return (Brush)theme["WarnLine"];
            if (look.Palette == Palettes.Server) return Solid(Rgb.Oklch(look.Light ? .5 : .75, .12, Palettes.ServerHue(s)));
            return (Brush)theme[chosen ? "Accent" : "Gauge"];
        }

        /// <summary>Картинка для выбора палитры. У «Горизонта» это кусочек настоящей шапки, у остальных их цвета.</summary>
        public static Brush Preview(string palette, string accent, double hour, bool forest)
        {
            if (palette == Palettes.Horizon) return Picture(Palettes.Compute(palette, false, hour, accent, null, forest), hour, forest);
            Rgb own;
            if (!Rgb.TryParse(accent, out own)) own = Rgb.Parse(Palettes.Accents[0]);
            var c = palette == Palettes.Sky ? new[] { "#2E3A78", "#2472A9", "#9A3F63", "#1B1F4B" }.Select(Rgb.Parse).ToArray()
                : palette == Palettes.Server ? new[] { 25, 150, 235, 320 }.Select(h => Rgb.Oklch(.55, .13, h)).ToArray()
                : palette == Palettes.Load ? new[] { 0, .35, .7, 1 }.Select(v => Palettes.HeatBright(v, false)).ToArray()
                : new[] { own, Rgb.Oklch(.4, .12, own.Hue + 40 * Palettes.Side(own.Hue)) };
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (var i = 0; i < c.Length; i++) b.GradientStops.Add(new GradientStop(ToColor(c[i]), (double)i / (c.Length - 1)));
            b.Freeze();
            return b;
        }

        /// <summary>Картинка для выбора неба. «По часам» показывает день и ночь пополам.</summary>
        public static Brush SkyPreview(string palette, string sky, string accent, bool forest)
        {
            Func<string, Brush> one = name => { var at = Palettes.SkyHour(name, 13); return Picture(Palettes.Compute(palette, false, at, accent, null, forest), at, forest); };
            if (sky != Palettes.Clock) return one(sky);
            var both = new DrawingGroup();
            both.Children.Add(new GeometryDrawing(one("day"), null, new RectangleGeometry(new Rect(-.45, 0, 2, 1))));
            var night = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(1, 0, 1, 1)) };
            night.Children.Add(new GeometryDrawing(one("night"), null, new RectangleGeometry(new Rect(.45, 0, 2, 1))));
            both.Children.Add(night);
            return Whole(both, new Rect(0, 0, 2, 1));
        }

        private static Brush Whole(Drawing d, Rect part)
        {
            var b = new DrawingBrush(d) { Viewbox = part, ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.UniformToFill };
            b.Freeze();
            return b;
        }

        private static Brush Picture(Look c, double hour, bool forest)
        {
            var part = new Rect(-170, 72, 252, 126);
            var all = new DrawingGroup();
            var back = new LinearGradientBrush(new GradientStopCollection(new[] { new GradientStop(ToColor(c.Sky1), 0), new GradientStop(ToColor(c.Sky2), .45), new GradientStop(ToColor(c.Sky3), .66) }), new Point(0, 0), new Point(0, 1));
            all.Children.Add(new GeometryDrawing(back, null, new RectangleGeometry(part)));
            var stars = new DrawingGroup { Opacity = Scenery.Dark(hour) * .9 };
            stars.Children.Add(new GeometryDrawing(Solid(c.Sun), null, Scenery.Stars));
            all.Children.Add(stars);
            var at = Scenery.Sun(hour, false);
            all.Children.Add(new GeometryDrawing(Halo(c.Sun), null, new EllipseGeometry(new Point(at[0], at[1]), 60, 60)));
            all.Children.Add(new GeometryDrawing(Solid(c.Sun), null, new EllipseGeometry(new Point(at[0], at[1]), at[2], at[2])));
            foreach (var s in Scenery.Of(forest, false).Where(s => s.Paint != "Bg"))
            {
                var g = new DrawingGroup { Opacity = s.Opacity };
                var brush = Solid(ColorOf(c, s.Paint));
                g.Children.Add(s.Line == 0 ? new GeometryDrawing(brush, null, s.Form) : new GeometryDrawing(null, new Pen(brush, s.Line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, s.Form));
                all.Children.Add(g);
            }
            all.ClipGeometry = new RectangleGeometry(part);
            return Whole(all, part);
        }

        private static Brush Solid(Rgb c)
        {
            var b = new SolidColorBrush(ToColor(c));
            b.Freeze();
            return b;
        }

        // ---------- Заголовок окна ----------

        /// <summary>Красит заголовок под цвета окна. На Windows 10 он просто тёмный или светлый.</summary>
        /// <param name="overBand">Главное окно: заголовок продолжает шапку, поэтому он всегда тёмный.</param>
        public static void TitleBar(Window window, bool overBand = false)
        {
            if (Current == null) return;
            Color a = ToColor(overBand ? Current.Sky0 : Current.Bg), b = overBand ? Colors.White : ToColor(Current.Ink);
            var handle = new WindowInteropHelper(window).Handle;
            Set(handle, 20, Current.Light && !overBand ? 0 : 1);
            Set(handle, 35, a.R | a.G << 8 | a.B << 16); // цвет заголовка и текста на нём, Windows 11
            Set(handle, 36, b.R | b.G << 8 | b.B << 16);
        }

        private static void Set(IntPtr window, int attribute, int value)
        {
            if (window != IntPtr.Zero) DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
