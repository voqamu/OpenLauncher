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

    /// <summary>Все цвета окна в один момент. Имена те же, что у кистей в Theme.xaml.</summary>
    public sealed class Look
    {
        public Rgb Bg, Raised, Control, ControlHover, Field, Edge, Popup, Selected, Line, Track, Ink, Muted, Gauge, SwitchOff;
        public Rgb Accent, AccentHover, OnAccent, Warn, WarnLine, WarnSoft, Danger, DangerSoft, Play, PlayHover, OnPlay;

        /// <summary>Шапка сверху вниз. На первых трёх цветах лежит белый текст, четвёртый у горизонта.</summary>
        public Rgb Sky0, Sky1, Sky2, Sky3;
        /// <summary>Пейзаж: дальние скалы, плато с белым текстом, передний план, солнце или луна.</summary>
        public Rgb Far, Mid, Near, Sun;
        /// <summary>Два пятна света на палитрах «Сервер» и «Свой цвет» и жидкость на палитре «Загрузка».</summary>
        public Rgb Glow1, Glow2, Liquid;

        public string Palette;
        public bool Light;
        public double Hue;
        /// <summary>В шапке нарисовано небо.</summary>
        public bool HasSky { get { return Palette == Palettes.Horizon || Palette == Palettes.Sky; } }
    }

    public static class Palettes
    {
        public const string Horizon = "horizon", Sky = "sky", Server = "server", Load = "load", Own = "own";
        public static readonly string[] All = { Horizon, Sky, Server, Load, Own };
        public static readonly string[] Titles = { /*L*/"Горизонт", /*L*/"Небо", /*L*/"Сервер", /*L*/"Загрузка", /*L*/"Свой цвет" };
        public static readonly string[] Hints =
        {
            /*L*/"Бирюзовое окно, а в шапке небо. Цвет окна от времени не зависит",
            /*L*/"В шапке небо, и цвет окна меняется вместе с ним",
            /*L*/"У каждого сервера свой цвет",
            /*L*/"Шапка заполняется, как бак: чем больше игроков, тем выше уровень и горячее цвет",
            /*L*/"Один из пяти цветов ниже"
        };
        public static readonly string[] Accents = { "#FF8A3D", "#4CC38A", "#5AA9FF", "#C58BFF", "#FF7A9A" };
        public static readonly string[] AccentTitles = { /*L*/"оранжевый", /*L*/"зелёный", /*L*/"синий", /*L*/"сиреневый", /*L*/"розовый" };

        /// <summary>Небо в шапке: по часам компьютера или всегда одно и то же.</summary>
        public const string Clock = "clock";
        public static readonly string[] Skies = { Clock, "dawn", "day", "dusk", "night" };
        public static readonly string[] SkyTitles = { /*L*/"По часам", /*L*/"Рассвет", /*L*/"День", /*L*/"Закат", /*L*/"Ночь" };
        private static readonly double[] SkyHours = { 0, 6.8, 13, 19, 0 };

        /// <summary>Прозрачность тёмной подложки под ником и под цветным текстом в шапке.</summary>
        public const double Plate = .66, SolidPlate = .86;
        public static readonly Rgb PlateColor = Rgb.Parse("#0C161B"), Mark = Rgb.Parse("#F1B44C"), ErrorMark = Rgb.Parse("#FFB0A2");

        private struct Stop
        {
            public double At; public Rgb[] Colors;
            public Stop(double at, params string[] colors) { At = at; Colors = colors.Select(Rgb.Parse).ToArray(); }
        }

        // «Небо». Час суток: верх, середина, низ неба и цвет оформления. Верх и середина тёмные намеренно, на них лежит белый текст.
        private static readonly Stop[] Day =
        {
            new Stop(0, "#0B1030", "#1B1F4B", "#3A2F66", "#A9A4FF"), new Stop(5, "#1A1B45", "#43306B", "#A2506B", "#E79ABF"),
            new Stop(6.5, "#2E3A78", "#7A4A7C", "#F0A070", "#FFB08A"), new Stop(9, "#1F5A96", "#2C6FA8", "#A8D4E6", "#7CC4F0"),
            new Stop(13, "#12609E", "#2472A9", "#BFE0EA", "#72C7EE"), new Stop(17, "#1D5590", "#5A6296", "#F2B880", "#FFC48A"),
            new Stop(19, "#33306E", "#9A3F63", "#FF9A4D", "#FFA061"), new Stop(20.5, "#1D1D4E", "#5A2E62", "#C65A4A", "#F58C7A"),
            new Stop(22, "#0E1236", "#231F50", "#45356B", "#B9A2F5"), new Stop(24, "#0B1030", "#1B1F4B", "#3A2F66", "#A9A4FF")
        };

        // «Горизонт». Час суток: небо сверху вниз, солнце, скалы, плато и передний план Arizona, холмы, лес и ближний лес Rodina.
        private static readonly string[] Night = { "#0C1A20", "#152B33", "#25434B", "#3A5C61", "#E8EFE9", "#2C4850", "#1D3239", "#13242A", "#2A474E", "#1B3036", "#13242A" };
        private static readonly string[] Dawn = { "#27435A", "#546A7D", "#A37A74", "#F5D3A8", "#FFF0CC", "#C08E7C", "#704A47", "#3F2F33", "#8798A0", "#47625F", "#2A403F" };
        private static readonly string[] Noon = { "#1B5876", "#2A728E", "#4F92A8", "#DCE9DF", "#FFF6D8", "#D39A78", "#98543E", "#5E362C", "#6FA5A3", "#2F6357", "#1E443D" };
        private static readonly string[] Dusk = { "#1D3A4C", "#48606D", "#A86C56", "#F2B87C", "#FFE3AE", "#C57C5B", "#6B3F37", "#38282A", "#7F7277", "#3A4A4C", "#233335" };
        private static readonly Stop[] Hours =
        {
            new Stop(0, Night), new Stop(4.5, Night), new Stop(6.2, Dawn), new Stop(7.5, Dawn), new Stop(9.5, Noon),
            new Stop(16.5, Noon), new Stop(18.5, Dusk), new Stop(20, Dusk), new Stop(21.8, Night), new Stop(24, Night)
        };

        // Сколько занято на сервере: тёмный цвет для шапки и яркий для оформления.
        private static readonly Stop[] Heat =
        {
            new Stop(0, "#0E5F5A", "#3CC4A8"), new Stop(.35, "#4E6414", "#B7CF4A"), new Stop(.7, "#955608", "#F5B041"), new Stop(1, "#B3321C", "#F47C66")
        };

        private static readonly Rgb White = Rgb.Parse("#FFFFFF"), Black = Rgb.Parse("#000000"), Dark = Rgb.Parse("#101418"), Deep = Rgb.Parse("#0A0D0F");

        private static Rgb[] At(Stop[] stops, double t)
        {
            t = Math.Min(stops[stops.Length - 1].At, Math.Max(stops[0].At, t));
            var i = 0;
            while (i < stops.Length - 2 && t > stops[i + 1].At) i++;
            var part = (t - stops[i].At) / (stops[i + 1].At - stops[i].At);
            return stops[i].Colors.Select((c, k) => c.Mix(stops[i + 1].Colors[k], part)).ToArray();
        }

        /// <summary>Неизвестное имя из settings.json заменяется палитрой по умолчанию.</summary>
        public static string Known(string palette) { return Array.IndexOf(All, palette) < 0 ? Horizon : palette; }
        public static string KnownSky(string sky) { return Array.IndexOf(Skies, sky) < 0 ? Clock : sky; }

        /// <summary>Час, который показывает небо: настоящий или свой у выбранного времени суток.</summary>
        public static double SkyHour(string sky, double now)
        {
            var i = Array.IndexOf(Skies, sky);
            return i <= 0 ? now : SkyHours[i];
        }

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

        /// <summary>Затемняет цвет, пока белый текст на нём не станет читаться.</summary>
        private static Rgb UnderWhite(Rgb c, double min) { while (Rgb.Contrast(White, c) < min) c = c.Mix(Black, .03); return c; }

        /// <summary>Делает цвет светлее или темнее, пока он не станет заметен на всех этих фонах.</summary>
        private static Rgb Seen(Rgb c, bool light, double min, params Rgb[] on)
        {
            for (var i = 0; i < 80 && on.Any(b => Rgb.Contrast(c, b) < min); i++) c = c.Mix(light ? Black : White, .03);
            return c;
        }

        public static double Apart(double a, double b) { var d = Math.Abs(a - b) % 360; return Math.Min(d, 360 - d); }

        /// <summary>Предупреждение янтарное. Если сам цвет окна близок к янтарному, берётся лимонный или красный оттенок, чтобы предупреждение с ним не сливалось.</summary>
        private static double WarnHue(double accent)
        {
            return Apart(accent, 78) >= 45 ? 78 : new[] { 25.0, 96 }.OrderByDescending(h => Apart(accent, h)).First();
        }

        /// <param name="hour">Час суток с долями, от 0 до 24. См. SkyHour.</param>
        /// <param name="accent">Свой цвет из настроек.</param>
        /// <param name="server">Выбранный сервер или null.</param>
        /// <param name="rodina">Лес Rodina вместо скал Arizona.</param>
        public static Look Compute(string palette, bool light, double hour, string accent, Server server, bool rodina = false)
        {
            var look = new Look { Palette = Known(palette), Light = light, Ink = Rgb.Parse(light ? "#182023" : "#EDF2F1") };
            if (look.Palette == Horizon)
            {
                var c = At(Hours, hour);
                look.Sky0 = c[0]; look.Sky1 = c[1]; look.Sky2 = c[2]; look.Sky3 = c[3]; look.Sun = c[4];
                look.Far = c[rodina ? 8 : 5]; look.Mid = c[rodina ? 9 : 6]; look.Near = c[rodina ? 10 : 7];
                Turquoise(look);
                return look;
            }

            Rgb bright;
            if (look.Palette == Sky)
            {
                var c = At(Day, hour);
                bright = c[3];
                look.Sky0 = c[0]; look.Sky1 = c[0].Mix(c[1], .6); look.Sky2 = UnderWhite(c[1].Mix(c[2], .15), 3.2); look.Sky3 = c[2];
                var shine = Math.Max(0, Math.Min(1, Math.Sin(Math.PI * (hour - 5.5) / 15) * 1.4));
                var ground = c[2].Mix(c[1], .5).Mix(Rgb.Parse(rodina ? "#3F7F68" : "#D0744A"), .8 * shine);
                var night = Rgb.Parse(rodina ? "#0B1A22" : "#1E0F1C");
                look.Far = ground.Mix(night, .3); look.Mid = UnderWhite(ground.Mix(night, .55), 5); look.Near = ground.Mix(night, .8);
                look.Sun = Rgb.Parse("#E8EAF6").Mix(Rgb.Parse("#FFF3CF").Mix(c[2], .15), Math.Min(1, shine * 3));
            }
            else if (look.Palette == Load)
            {
                var c = At(Heat, Fullness(server));
                bright = c[1];
                look.Sky0 = c[0].Mix(Deep, .72); look.Sky1 = c[0].Mix(Deep, .66); look.Sky2 = c[0].Mix(Deep, .6); look.Sky3 = c[0].Mix(Deep, .55);
                look.Liquid = UnderWhite(c[0], 4.6);
            }
            else
            {
                Rgb own;
                if (!Rgb.TryParse(accent, out own)) own = Rgb.Parse(Accents[0]); // в settings.json вписали не цвет
                var h = look.Palette == Server && server != null ? ServerHue(server) : own.Hue;
                var side = Side(h);
                bright = Rgb.Oklch(.79, .12, h);
                look.Sky0 = UnderWhite(Rgb.Oklch(.38, .11, h), 4.6); look.Sky1 = UnderWhite(Rgb.Oklch(.35, .11, h + 15 * side), 4.6);
                look.Sky2 = UnderWhite(Rgb.Oklch(.31, .1, h + 35 * side), 4.6); look.Sky3 = UnderWhite(Rgb.Oklch(.26, .08, h + 55 * side), 4.6);
                look.Glow1 = UnderWhite(Rgb.Oklch(.48, .14, h + 12 * side), 4.8); look.Glow2 = UnderWhite(Rgb.Oklch(.45, .13, h + 50 * side), 4.8);
            }
            Tint(look, bright);
            return look;
        }

        /// <summary>Готовые цвета «Горизонта», от часов и сервера не зависят.</summary>
        private static void Turquoise(Look look)
        {
            var light = look.Light;
            Func<string, string, Rgb> c = (dark, bright) => Rgb.Parse(light ? bright : dark);
            look.Accent = c("#45C8B4", "#0A6B5F"); look.AccentHover = c("#63D7C5", "#08564C"); look.OnAccent = c("#06251F", "#FFFFFF");
            look.Bg = c("#15191B", "#F5F4F0"); look.Raised = c("#1D2325", "#EAE8E1"); look.Control = c("#293134", "#DEDBD2"); look.ControlHover = c("#343E42", "#D1CDC2");
            look.Field = c("#1D2325", "#FFFFFF"); look.Edge = c("#74827F", "#79827F"); look.Popup = c("#22292C", "#FFFFFF"); look.Selected = c("#1B3634", "#CFE6DF");
            look.Line = c("#2D3639", "#D8D5CB"); look.Track = c("#343E42", "#D8D5CB"); look.Muted = c("#A3AFB1", "#525C60"); look.Gauge = c("#77868A", "#79868A"); look.SwitchOff = c("#6B787B", "#7B8588");
            look.Warn = c("#F1B44C", "#875000"); look.WarnLine = c("#F1B44C", "#A86400"); look.WarnSoft = c("#33291A", "#F6E4C1");
            look.Danger = c("#FF9280", "#AB2F18"); look.DangerSoft = c("#3A2321", "#F9DFD8");
            look.Play = Rgb.Parse("#45C8B4"); look.PlayHover = Rgb.Parse("#63D7C5"); look.OnPlay = Rgb.Parse("#06251F");
            look.Hue = look.Play.Hue;
        }

        /// <summary>Окно в оттенке палитры: та же светлота, что у «Горизонта», другой цвет.</summary>
        private static void Tint(Look look, Rgb bright)
        {
            var light = look.Light;
            var hue = look.Hue = bright.Hue;
            look.Play = bright; look.PlayHover = bright.Mix(White, .18); look.OnPlay = Dark;
            look.Accent = bright; look.OnAccent = Dark;
            if (light)
            {
                look.OnAccent = White;
                var l = .52;
                do look.Accent = Rgb.Oklch(l, .12, hue); while (Rgb.Contrast(look.Accent, White) < 6.2 && (l -= .01) > .3);
            }
            look.AccentHover = look.Accent.Mix(light ? Black : White, .15);
            Func<double, double, double, double, Rgb> c = (dark, chroma, l, bright2) => light ? Rgb.Oklch(l, bright2, hue) : Rgb.Oklch(dark, chroma, hue);
            look.Bg = c(.205, .008, .968, .005); look.Raised = c(.25, .01, .93, .009); look.Control = c(.305, .014, .89, .014); look.ControlHover = c(.355, .016, .85, .018);
            look.Field = light ? White : look.Raised; look.Popup = light ? White : Rgb.Oklch(.27, .012, hue);
            look.Line = c(.325, .014, .87, .012); look.Track = c(.36, .016, .87, .014); look.Muted = c(.745, .016, .46, .02);
            look.Selected = look.Bg.Mix(look.Accent, light ? .15 : .17);
            look.Edge = Seen(c(.59, .016, .6, .016), light, 3.1, look.Bg, look.Field, look.Popup);
            look.Gauge = Seen(c(.61, .016, .62, .016), light, 3.1, look.Bg); look.SwitchOff = Seen(c(.57, .016, .61, .016), light, 3.1, look.Bg);

            var warn = WarnHue(hue);
            look.WarnSoft = light ? Rgb.Oklch(.925, .05, warn) : look.Bg.Mix(Rgb.Oklch(.82, .13, warn), .13);
            look.Warn = light ? Rgb.Oklch(.5, .11, Math.Min(warn, 93)) : Rgb.Oklch(.85, .15, warn);
            look.Warn = Seen(look.Warn, light, 4.6, look.Bg, look.Raised, look.Selected, look.WarnSoft);
            look.WarnLine = Seen(light ? Rgb.Oklch(.62, .13, warn) : look.Warn, light, 3.1, look.Bg, look.Selected);
            look.DangerSoft = Rgb.Parse(light ? "#F9DFD8" : "#3A2321");
            look.Danger = Seen(Rgb.Parse(light ? "#AB2F18" : "#FF9280"), light, 4.6, look.Bg, look.Popup, look.DangerSoft);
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
