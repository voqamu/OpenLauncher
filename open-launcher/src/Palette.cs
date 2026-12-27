// Цвета окна. Здесь только расчёты, без WPF: какие цвета нужны для выбранной палитры, сервера и времени суток.
// Окно их показывает в LookView.cs.
using System;
using System.Globalization;
using System.Linq;

namespace OpenLauncher
{
    /// <summary>Цвет в sRGB, каждая составляющая от 0 до 1.</summary>
    public struct Rgb
    {
        public double R, G, B;

        public Rgb(double r, double g, double b) { R = Clamp(r); G = Clamp(g); B = Clamp(b); }

        /// <summary>Разбирает запись вида #RRGGBB. false, если это не она.</summary>
        public static bool TryParse(string text, out Rgb color)
        {
            int n;
            color = new Rgb();
            if (text == null || text.Length != 7 || text[0] != '#' || !int.TryParse(text.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n)) return false;
            color = new Rgb((n >> 16) / 255.0, (n >> 8 & 255) / 255.0, (n & 255) / 255.0);
            return true;
        }

        public static Rgb Parse(string text)
        {
            Rgb c;
            if (!TryParse(text, out c)) throw new FormatException(L.T("не цвет: ") + text);
            return c;
        }

        /// <summary>Цвет по светлоте, насыщенности и оттенку OKLCH. В нём цвета одной светлоты и правда выглядят одинаково светлыми.</summary>
        public static Rgb Oklch(double light, double chroma, double hue)
        {
            double a = chroma * Math.Cos(hue * Math.PI / 180), b = chroma * Math.Sin(hue * Math.PI / 180);
            var l = Math.Pow(light + .3963377774 * a + .2158037573 * b, 3);
            var m = Math.Pow(light - .1055613458 * a - .0638541728 * b, 3);
            var s = Math.Pow(light - .0894841775 * a - 1.291485548 * b, 3);
            return new Rgb(Gamma(4.0767416621 * l - 3.3077115913 * m + .2309699292 * s),
                Gamma(-1.2684380046 * l + 2.6097574011 * m - .3413193965 * s),
                Gamma(-.0041960863 * l - .7034186147 * m + 1.707614701 * s));
        }

        /// <summary>Оттенок OKLCH в градусах.</summary>
        public double Hue
        {
            get
            {
                double r = Linear(R), g = Linear(G), b = Linear(B);
                var l = Math.Pow(.4122214708 * r + .5363325363 * g + .0514459929 * b, 1 / 3.0);
                var m = Math.Pow(.2119034982 * r + .6806995451 * g + .1073969566 * b, 1 / 3.0);
                var s = Math.Pow(.0883024619 * r + .2817188376 * g + .6299787005 * b, 1 / 3.0);
                return (Math.Atan2(.0259040371 * l + .7827717662 * m - .808675766 * s, 1.9779984951 * l - 2.428592205 * m + .4505937099 * s) * 180 / Math.PI + 360) % 360;
            }
        }

        public Rgb Mix(Rgb other, double part)
        {
            return new Rgb(R + (other.R - R) * part, G + (other.G - G) * part, B + (other.B - B) * part);
        }

        /// <summary>Контраст по WCAG, от 1 до 21. Для обычного текста нужно не меньше 4,5.</summary>
        public static double Contrast(Rgb a, Rgb b)
        {
            double x = a.Luminance, y = b.Luminance;
            return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
        }

        private double Luminance { get { return .2126 * Linear(R) + .7152 * Linear(G) + .0722 * Linear(B); } }
        private static double Clamp(double v) { return double.IsNaN(v) ? 0 : Math.Min(1, Math.Max(0, v)); }
        private static double Linear(double v) { return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
        private static double Gamma(double v) { v = Clamp(v); return v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055; }
    }

    /// <summary>Все цвета окна в один момент.</summary>
    public sealed class Look
    {
        public Rgb Accent, OnAccent, Bg, Rail, Panel, Field, FieldHover, Line, Off, Ink, Muted, Warn, Selected, RailSelected;
        /// <summary>Панель запуска: верх, середина и низ. Текст на ней всегда белый.</summary>
        public Rgb Top, Middle, Bottom;
        public string Palette;
        public bool Light;
        public double Hue;
    }

    public static class Palettes
    {
        public const string Sky = "sky", Server = "server", Load = "load", Own = "own";
        public static readonly string[] All = { Sky, Server, Load, Own };
        public static readonly string[] Titles = { /*ru*/"Небо", /*ru*/"Сервер", /*ru*/"Загрузка", /*ru*/"Свой цвет" };
        public static readonly string[] Hints =
        {
            /*ru*/"Панель запуска показывает небо по часам компьютера, цвет окна идёт следом",
            /*ru*/"У каждого сервера свой цвет",
            /*ru*/"Панель заполняется, как бак: чем больше игроков, тем выше уровень и горячее цвет",
            /*ru*/"Один из пяти цветов ниже"
        };
        public static readonly string[] Accents = { "#FF8A3D", "#4CC38A", "#5AA9FF", "#C58BFF", "#FF7A9A" };

        private struct Stop
        {
            public double At; public Rgb[] Colors;
            public Stop(double at, params string[] colors) { At = at; Colors = colors.Select(Rgb.Parse).ToArray(); }
        }

        // Час суток: верх, середина, низ неба и цвет оформления. Верх и середина тёмные намеренно, на них лежит белый текст.
        private static readonly Stop[] Day =
        {
            new Stop(0, "#0B1030", "#1B1F4B", "#3A2F66", "#A9A4FF"), new Stop(5, "#1A1B45", "#43306B", "#A2506B", "#E79ABF"),
            new Stop(6.5, "#2E3A78", "#7A4A7C", "#F0A070", "#FFB08A"), new Stop(9, "#1F5A96", "#2C6FA8", "#A8D4E6", "#7CC4F0"),
            new Stop(13, "#12609E", "#2472A9", "#BFE0EA", "#72C7EE"), new Stop(17, "#1D5590", "#5A6296", "#F2B880", "#FFC48A"),
            new Stop(19, "#33306E", "#9A3F63", "#FF9A4D", "#FFA061"), new Stop(20.5, "#1D1D4E", "#5A2E62", "#C65A4A", "#F58C7A"),
            new Stop(22, "#0E1236", "#231F50", "#45356B", "#B9A2F5"), new Stop(24, "#0B1030", "#1B1F4B", "#3A2F66", "#A9A4FF")
        };

        // Сколько занято на сервере: тёмный цвет для панели и яркий для оформления.
        private static readonly Stop[] Heat =
        {
            new Stop(0, "#0E5F5A", "#3CC4A8"), new Stop(.35, "#4E6414", "#B7CF4A"), new Stop(.7, "#955608", "#F5B041"), new Stop(1, "#B3321C", "#F47C66")
        };

        private static readonly Rgb White = Rgb.Parse("#FFFFFF"), Dark = Rgb.Parse("#101418"), Night = Rgb.Parse("#0A0D0F");

        private static Rgb[] At(Stop[] stops, double t)
        {
            t = Math.Min(stops[stops.Length - 1].At, Math.Max(stops[0].At, t));
            var i = 0;
            while (i < stops.Length - 2 && t > stops[i + 1].At) i++;
            var part = (t - stops[i].At) / (stops[i + 1].At - stops[i].At);
            return stops[i].Colors.Select((c, k) => c.Mix(stops[i + 1].Colors[k], part)).ToArray();
        }

        /// <summary>Неизвестное имя из settings.json заменяется палитрой по умолчанию.</summary>
        public static string Known(string palette) { return Array.IndexOf(All, palette) < 0 ? Sky : palette; }

        /// <summary>Оттенок сервера. Соседние номера далеко друг от друга, болотные оттенки пропущены.</summary>
        public static double ServerHue(Server server)
        {
            return (135 + (server.Number * 137.508 + 130) % 360 / 360 * 310) % 360;
        }

        /// <summary>В какую сторону уводить оттенок градиента, чтобы не попасть в болотный.</summary>
        public static int Side(double hue) { return hue < 100 || hue > 330 ? -1 : 1; }

        public static double Fullness(Server server)
        {
            return server == null || server.MaxPlayers <= 0 ? 0 : Math.Min(1, Math.Max(0, (double)server.Online / server.MaxPlayers));
        }

        public static Rgb HeatBright(double load, bool light) { return At(Heat, load)[light ? 0 : 1]; }
        public static Rgb HeatDark(double load) { return At(Heat, load)[0]; }

        /// <param name="hour">Час суток с долями, от 0 до 24.</param>
        /// <param name="accent">Свой цвет из настроек.</param>
        /// <param name="server">Выбранный сервер или null.</param>
        public static Look Compute(string palette, bool light, double hour, string accent, Server server)
        {
            var look = new Look { Palette = Known(palette), Light = light };
            Rgb bright;
            if (look.Palette == Sky)
            {
                var c = At(Day, hour);
                look.Top = c[0]; look.Middle = c[1]; look.Bottom = c[2]; bright = c[3];
            }
            else if (look.Palette == Load)
            {
                var c = At(Heat, Fullness(server));
                look.Top = c[0].Mix(Night, .72); look.Middle = c[0].Mix(Night, .6); look.Bottom = c[0]; bright = c[1];
            }
            else
            {
                Rgb own;
                if (!Rgb.TryParse(accent, out own)) own = Rgb.Parse(Accents[0]); // в settings.json вписали не цвет
                var h = look.Palette == Server && server != null ? ServerHue(server) : own.Hue;
                look.Top = Rgb.Oklch(.4, .12, h); look.Middle = Rgb.Oklch(.33, .11, h + 30 * Side(h)); look.Bottom = Rgb.Oklch(.24, .08, h + 55 * Side(h));
                bright = Rgb.Oklch(.79, .12, h);
            }

            var hue = look.Hue = bright.Hue;
            look.Accent = bright;
            look.OnAccent = Dark;
            if (light)
            {
                look.OnAccent = White;
                var l = .52;
                do look.Accent = Rgb.Oklch(l, .12, hue); while (Rgb.Contrast(look.Accent, White) < 6.2 && (l -= .01) > .3);
            }
            look.Bg = light ? Rgb.Oklch(.975, .005, hue) : Rgb.Oklch(.2, .008, hue);
            look.Rail = light ? Rgb.Oklch(.945, .01, hue) : Rgb.Oklch(.165, .008, hue);
            look.Panel = light ? White : Rgb.Oklch(.25, .01, hue);
            look.Field = light ? Rgb.Oklch(.905, .014, hue) : Rgb.Oklch(.3, .016, hue);
            look.FieldHover = light ? Rgb.Oklch(.87, .018, hue) : Rgb.Oklch(.35, .018, hue);
            look.Line = light ? Rgb.Oklch(.88, .014, hue) : Rgb.Oklch(.32, .016, hue);
            look.Off = light ? Rgb.Oklch(.72, .02, hue) : Rgb.Oklch(.43, .018, hue);
            look.Ink = Rgb.Parse(light ? "#191D20" : "#EEF0F1");
            look.Muted = light ? Rgb.Oklch(.44, .025, hue) : Rgb.Oklch(.74, .018, hue);
            look.Warn = Rgb.Parse(light ? "#A8331C" : "#FFB4A8");
            look.Selected = look.Bg.Mix(look.Accent, .13);
            look.RailSelected = look.Rail.Mix(look.Accent, .17);
            return look;
        }
    }

    /// <summary>Вопрос лаунчера, разобранный на заголовок, пояснение и подпись кнопки.</summary>
    public sealed class Question
    {
        public string Title, Text, Yes, No;
        private static readonly string[] NotVerbs = { "Does", "Have", "This", "What", "Really", "Everything" };

        /// <summary>«Починить игру Arizona? ...» превращается в заголовок и кнопку «Починить». Если глагола нет, кнопки «Да» и «Нет».</summary>
        public static Question Parse(string text)
        {
            var q = new Question { Title = "", Text = text.Trim(), Yes = L.T("Да"), No = L.T("Нет") };
            var mark = q.Text.IndexOf('?');
            if (mark < 0) return q;
            var start = q.Text.LastIndexOfAny(new[] { '.', '\n' }, mark) + 1;
            var asked = q.Text.Substring(start, mark - start).Trim();
            var verb = asked.Split(' ')[0];
            if (verb.Length > 3 && char.IsUpper(verb[0]) && (L.IsEnglish ? !NotVerbs.Contains(verb) : verb.EndsWith(/*ru*/"ть"))) { q.Yes = verb; q.No = L.T("Отмена"); }
            if (start > 0 || asked.Length > 90) return q; // вопрос в середине текста, отрывать его нельзя
            q.Title = q.Text.Substring(0, mark + 1);
            q.Text = q.Text.Substring(mark + 1).Trim();
            return q;
        }
    }
}
