// Показывает цвета из Palette.cs: красит общие стили, рисует картинку на панели запуска и двигает её.
//
// Движение дешёвое намеренно: кадров не больше 20 в секунду, а когда идёт игра, окно свёрнуто или анимация выключена
// в Windows либо в настройках лаунчера, картинка стоит на месте.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace OpenLauncher
{
    public sealed class LookView
    {
        private const double Width = 280, Height = 688;  // размер, в котором нарисован пейзаж
        private const int Frames = 20;

        private readonly ResourceDictionary theme;
        private readonly Border side;
        private readonly Canvas art = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        private readonly GradientStop[] sky = { new GradientStop(), new GradientStop(), new GradientStop() };
        private readonly Dictionary<string, SolidColorBrush> paint = new Dictionary<string, SolidColorBrush>();
        private readonly List<GradientStop> glow = new List<GradientStop>();
        private readonly List<AnimationClock> clocks = new List<AnimationClock>();
        private string drawn = "";
        private bool moving;
        private Look look;
        private double hour, load;

        private Canvas scene;                            // пейзаж прижат к низу панели
        private Ellipse sun, halo;
        private UIElement stars, clouds;
        private TranslateTransform level;

        /// <param name="panel">Панель запуска, фон которой рисуется здесь.</param>
        public LookView(ResourceDictionary resources, Border panel, Panel place)
        {
            theme = resources;
            side = panel;
            side.Background = new LinearGradientBrush(new GradientStopCollection(sky), new Point(0, 0), new Point(0, 1));
            place.Children.Insert(0, art);
            side.SizeChanged += (s, e) => { if (look != null) Arrange(false); };
        }

        /// <summary>Общие стили с начальными цветами. Окно, у которого есть хозяин, берёт словарь хозяина.</summary>
        public static ResourceDictionary LoadTheme(Look colors)
        {
            ResourceDictionary d;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                d = (ResourceDictionary)XamlReader.Load(s);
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

        private static void Fill(ResourceDictionary d, Look look, bool smooth)
        {
            Current = look;
            var colors = new Dictionary<string, Rgb>
            {
                { "Accent", look.Accent }, { "OnAccent", look.OnAccent }, { "Bg", look.Bg }, { "Rail", look.Rail }, { "Panel", look.Panel }, { "Field", look.Field },
                { "FieldHover", look.FieldHover }, { "Line", look.Line }, { "Off", look.Off }, { "Ink", look.Ink }, { "Muted", look.Muted }, { "Warn", look.Warn },
                { "Selected", look.Selected }, { "RailSelected", look.RailSelected }
            };
            foreach (var c in colors)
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
        /// <param name="scenery">Чей пейзаж рисовать: пустыню Arizona или лес Rodina.</param>
        public void Show(Look colors, double hourNow, double fullness, bool scenery, bool smooth)
        {
            var first = look == null;
            look = colors; hour = hourNow; load = fullness;
            Fill(theme, look, smooth);
            Draw(look.Palette == Palettes.Own ? Palettes.Server : look.Palette, scenery);
            var stops = new[] { look.Top, look.Middle, look.Bottom };
            for (var i = 0; i < 3; i++) Turn(sky[i], GradientStop.ColorProperty, sky[i].Color, ToColor(stops[i]), smooth && !first);
            Arrange(smooth && !first);
        }

        /// <summary>Двигать картинку или остановить её на месте.</summary>
        public void Move(bool on)
        {
            moving = on;
            foreach (var c in clocks) if (on) c.Controller.Resume(); else c.Controller.Pause();
        }

        // ---------- Рисунок ----------

        private void Draw(string kind, bool rodina)
        {
            var key = kind + rodina;
            if (key == drawn) return;
            drawn = key;
            foreach (var c in clocks) c.Controller.Remove();
            clocks.Clear(); paint.Clear(); glow.Clear(); art.Children.Clear();
            scene = null; level = null;
            if (kind == Palettes.Sky) DrawSky(rodina);
            else if (kind == Palettes.Load) DrawTank();
            else DrawGlow();
            Move(moving);
        }

        private void DrawSky(bool rodina)
        {
            scene = new Canvas { Width = Width, Height = Height };
            var dots = new GeometryGroup();
            for (var i = 0; i < 34; i++) { var r = .6 + i % 3 * .35; dots.Children.Add(new EllipseGeometry(new Point((i * i * 37 + i * 71) % 279, 248 + (i * i * 23 + i * 47) % 150), r, r)); }
            dots.Freeze();
            stars = Add(scene, new Path { Data = dots, Fill = Brushes.White });
            var light = new RadialGradientBrush(Color.FromArgb(115, 255, 255, 255), Color.FromArgb(0, 255, 255, 255));
            light.Freeze();
            halo = Add(scene, new Ellipse { Width = 132, Height = 132, Fill = light });
            sun = Add(scene, new Ellipse { Fill = Paint("sun") });
            clouds = Add(scene, new Path { Fill = Brushes.White, Data = Shape("M-30 322q30 -16 62 -6 26 -14 50 6 24 2 28 8H-40q2 -6 10 -8Z M150 288q18 -10 38 -3 18 -6 32 4 14 1 18 6h-98q2 -6 10 -7Z") });
            Drift(clouds, 70, 0, 40);
            var hills = rodina ? new[] { "M0 430q50 -46 110 -26t90 -10 80 20V700H0Z", Wood(410, .9, 19, 4), Wood(462, 1.35, 33, 5) }
                : new[] { "M0 412V392L22 388 28 358H76L84 386 124 394 158 391 167 345H229L236 389 280 396V480H0Z", "M0 470V436L40 430 47 386H67L72 426 146 436 198 430 208 406H246L254 428 280 432V520H0Z", "M0 700V486q60 -24 130 -8t150 -10V700Z" };
            for (var i = 0; i < 3; i++) Add(scene, new Path { Data = Shape(hills[i]), Fill = Paint("hill" + i) });
            Add(art, scene);
        }

        private void DrawTank()
        {
            level = new TranslateTransform(0, Height);
            var tank = new Canvas { RenderTransform = level };
            const string wave = "M-280 8q35 -14 70 0t70 0 70 0 70 0 70 0 70 0 70 0 70 0 70 0 70 0 70 0 70 0V2600H-280Z";
            Drift(Add(tank, new Path { Data = Shape(wave), Fill = Paint("back"), Opacity = .5 }), 280, 0, 14, false);
            var liquid = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, Height) };
            for (var i = 0; i < 2; i++) { glow.Add(new GradientStop(Colors.Black, i)); liquid.GradientStops.Add(glow[i]); }
            Drift(Add(tank, new Path { Data = Shape("M0 8q70 -18 140 0t140 0 140 0 140 0V2600H0Z"), Fill = liquid }), -280, 0, 9, false);
            Add(art, tank);
        }

        private void DrawGlow()
        {
            for (var i = 0; i < 2; i++)
            {
                var brush = new RadialGradientBrush();
                for (var k = 0; k < 2; k++) { var stop = new GradientStop(Colors.Transparent, k); glow.Add(stop); brush.GradientStops.Add(stop); }
                var e = Add(art, new Ellipse { Width = 400, Height = 400, Fill = brush });
                Canvas.SetLeft(e, i == 0 ? 40 : -200);
                Canvas.SetTop(e, i == 0 ? -120 : 260);
                Drift(e, i == 0 ? -90 : 110, i == 0 ? 70 : -80, i == 0 ? 14 : 18);
            }
        }

        private static T Add<T>(Canvas where, T what) where T : UIElement
        {
            where.Children.Add(what);
            return what;
        }

        /// <summary>F1 закрашивает и то, что перекрылось: иначе в лесу были бы дыры.</summary>
        private static Geometry Shape(string data)
        {
            var g = Geometry.Parse("F1 " + data);
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        private SolidColorBrush Paint(string name)
        {
            return paint[name] = new SolidColorBrush();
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

        private static string Wood(double y, double k, double step, double jump)
        {
            var s = new StringBuilder();
            Func<double, string> n = v => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " ";
            var foot = n(y + 40 * k);
            s.Append("M0 " + foot + "V700H280V" + foot + "Z");
            var i = 0;
            for (double x = -4; x < 290; x += step, i++)
            {
                var z = k * (.8 + i * 13 % 5 * .1);
                s.Append("M" + n(x) + n(y + i * 37 % 5 * jump));
                foreach (var p in new[] { -9, 17, 5, 0, -9, 17, 6, 0, -10, 20, 34, 0, -10, -20, 6, 0, -9, -17, 5, 0 }.Select((v, j) => new { v, j }).GroupBy(p => p.j / 2))
                    s.Append("l" + n(p.First().v * z) + n(p.Last().v * z));
                s.Append("Z");
            }
            return s.ToString();
        }

        /// <summary>Расставляет и красит то, что зависит от времени, загрузки и высоты панели.</summary>
        private void Arrange(bool smooth)
        {
            double h = Math.Max(1, side.ActualHeight), w = side.ActualWidth;
            art.Width = w; art.Height = h;
            // Небо светлеет к горизонту. Верх панели с текстом остаётся тёмным при любой высоте.
            sky[1].Offset = look.Palette == Palettes.Sky ? Math.Max(.2, 1 - 385 / h) : .46;
            sky[2].Offset = look.Palette == Palettes.Sky ? Math.Max(.5, 1 - 234 / h) : .72;

            if (scene != null)
            {
                Canvas.SetTop(scene, h - Height);
                var part = (hour - 5.5) / 14.5;
                var isDay = part > 0 && part < 1;
                if (!isDay) part = (hour + 4) % 24 / 9.5;
                // В низком окне солнце не поднимается к полям и подписям.
                var top = Math.Max(310, Height - h + 290);
                double x = 30 + 220 * part, y = 418 - Math.Max(0, 418 - top) * Math.Sin(Math.PI * part), r = isDay ? 25 : 17;
                sun.Width = sun.Height = r * 2;
                Canvas.SetLeft(sun, x - r); Canvas.SetTop(sun, y - r);
                Canvas.SetLeft(halo, x - 66); Canvas.SetTop(halo, y - 66);
                var shine = isDay ? Math.Min(1, Math.Sin(Math.PI * part) * 1.4) : 0;
                var night = Math.Min(1, Math.Max(0, Math.Max(5.8 - hour, hour - 20) / 1.5));
                stars.Opacity = night * .9;
                clouds.Opacity = .22 - .14 * night;
                Dye("sun", isDay ? Rgb.Parse("#FFF3CF").Mix(look.Bottom, .15) : Rgb.Parse("#E8EAF6"), smooth);
                var rodina = drawn.EndsWith("True");
                var ground = look.Bottom.Mix(look.Middle, .5).Mix(Rgb.Parse(rodina ? "#3F7F68" : "#D0744A"), .8 * shine);
                var shade = new[] { .35, .62, .84 };
                for (var i = 0; i < 3; i++)
                    Dye("hill" + i, rodina && i == 0 ? look.Bottom.Mix(Rgb.Parse("#E4ECF4"), .35 - .25 * night) : ground.Mix(Rgb.Parse(rodina ? "#0B1A22" : "#1E0F1C"), shade[i] - .12 * shine), smooth);
            }
            else if (level != null)
            {
                var y = h * (1 - load);
                if (smooth) level.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(900)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                else { level.BeginAnimation(TranslateTransform.YProperty, null); level.Y = y; }
                Dye("back", look.Bottom, smooth);
                Turn(glow[0], GradientStop.ColorProperty, glow[0].Color, ToColor(look.Bottom), smooth);
                Turn(glow[1], GradientStop.ColorProperty, glow[1].Color, ToColor(look.Bottom.Mix(Palettes.HeatDark(0), .75)), smooth);
            }
            else
            {
                var lights = Glow(look.Hue);
                for (var i = 0; i < 4; i++)
                {
                    var c = ToColor(lights[i / 2]);
                    if (i % 2 == 1) c.A = 0;
                    Turn(glow[i], GradientStop.ColorProperty, glow[i].Color, c, smooth);
                }
            }
        }

        /// <summary>Два пятна света на палитрах «Сервер» и «Свой цвет».</summary>
        private static Rgb[] Glow(double hue)
        {
            return new[] { Rgb.Oklch(.5, .15, hue + 12 * Palettes.Side(hue)), Rgb.Oklch(.46, .14, hue + 50 * Palettes.Side(hue)) };
        }

        private void Dye(string name, Rgb c, bool smooth)
        {
            Turn(paint[name], SolidColorBrush.ColorProperty, paint[name].Color, ToColor(c), smooth);
        }

        // ---------- Кисти для списка и выбора палитры ----------

        /// <summary>Полоска онлайна в списке серверов.</summary>
        public Brush BarFor(Server s)
        {
            if (look.Palette == Palettes.Server) return Solid(look.Light ? Rgb.Oklch(.5, .12, Palettes.ServerHue(s)) : Rgb.Oklch(.75, .12, Palettes.ServerHue(s)));
            if (look.Palette != Palettes.Load) return (Brush)theme["Accent"];
            // Градиент рассчитан на полную полоску, а закрашенная часть показывает только своё начало.
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1 / Math.Max(.01, Palettes.Fullness(s)), 0) };
            foreach (var at in new[] { 0, .35, .7, 1 }) b.GradientStops.Add(new GradientStop(ToColor(Palettes.HeatBright(at, look.Light)), at));
            b.Freeze();
            return b;
        }

        public static Brush Preview(string palette, string accent)
        {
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

        private static Brush Solid(Rgb c)
        {
            var b = new SolidColorBrush(ToColor(c));
            b.Freeze();
            return b;
        }

        // ---------- Заголовок окна ----------

        /// <summary>Красит заголовок под цвета окна. На Windows 10 он просто тёмный или светлый.</summary>
        public static void TitleBar(Window window)
        {
            if (Current == null) return;
            Color a = ToColor(Current.Rail), b = ToColor(Current.Ink);
            var handle = new WindowInteropHelper(window).Handle;
            Set(handle, 20, Current.Light ? 0 : 1);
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
