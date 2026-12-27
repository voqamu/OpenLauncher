// Рисунок для шапки: скалы Arizona и лес Rodina. Здесь только формы и то, каким цветом из Look красить каждую.
//
// Высота рисунка всегда 208, а у сложенной шапки 72: на широком окне он продолжается в стороны, а не растягивается.
// Ноль по горизонтали стоит в середине окна. Солнце и дальние скалы живут в просвете от -196 до 54, где нет текста.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Media;

namespace OpenLauncher
{
    /// <summary>Одна форма рисунка.</summary>
    public sealed class Shape
    {
        public Geometry Form;
        /// <summary>Имя цвета из Look: Far, Mid, Near, Bg...</summary>
        public string Paint;
        public double Opacity = 1;
        /// <summary>Толщина линии. 0, если форма закрашена.</summary>
        public double Line;
    }

    public static class Scenery
    {
        public const double Full = 208, Small = 72;

        public static readonly Geometry Stars = Dots(false), StarsAbove = Dots(true);
        public static readonly Geometry CloudLeft = Form("M-196 101H-146A3 3 0 0 1 -146 107H-196A3 3 0 0 1 -196 101Z M-180 95H-128A3 3 0 0 1 -128 101H-180A3 3 0 0 1 -180 95Z");
        public static readonly Geometry CloudRight = Form("M-12 87H34A3 3 0 0 1 34 93H-12A3 3 0 0 1 -12 87Z M6 93H54A2.5 2.5 0 0 1 54 98H6A2.5 2.5 0 0 1 6 93Z");

        /// <summary>Земля того же цвета, что окно: поэтому список под шапкой продолжает горизонт.</summary>
        private static readonly Shape Ground = Fill("Bg", "M-1200 210V203Q-900 197 -600 203T0 203T600 202T1200 203V210Z"), SmallGround = Fill("Bg", "M-1200 73V69.5Q-900 67 -600 69.5T0 69.5T600 69T1200 69.5V73Z");

        private static readonly Shape[] Arizona =
        {
            Fill("Far", "M-1200 208V168L-214 168 -170 164 -60 166 60 163 1200 168V208Z", .55),
            Fill("Far", "M-172 180C-158 174 -147 162 -143 149L-142 138 -139 134 -136 136 -135 148 -133 149 -131 125 -128 122 -126 116 -115 114 -103 116 -98 119 -96 149C-91 162 -80 174 -64 180Z M-48 182C-30 174 -18 162 -14 149L-12 122 -8 119 -6 112 10 110 28 111 40 114 43 119 46 149C52 163 62 174 78 182Z"),
            Fill("Near", "M-172 180C-158 174 -147 162 -143 149L-142 138 -139 134 -136 136 -135 148 -133 149 -131 125 -128 122 -126 116 -119 115 -117 128 -120 149C-122 163 -128 174 -136 180Z M20 110.5L28 111 40 114 43 119 46 149C52 163 62 174 78 182H40C32 172 25 160 23 149L24 126Z", .3),
            Fill("Near", "M-143 148H-96L-95.5 150H-143.5Z M-14 148H46L46.5 150H-14.5Z M-2 118L0 134 -2 147 -4 147 -4 134Z", .22),
            Fill("Far", "M-1200 208V180Q-120 172 0 178T1200 180V208Z"),
            Fill("Mid", "M-1200 210V139L-902 139 -894 136 -650 136 -642 139 -474 139 -466 137 -338 137 -330 139 -242 139 -237 141 -202 141 -196 144 -191 146 -187 170C-178 182 -162 190 -140 195L-140 210Z M1200 210V138L842 138 834 135 566 135 558 138 392 138 384 136 236 136 228 139 104 139 98 141 64 141 58 145 54 170C46 182 32 190 12 195L12 210Z"),
            Fill("Near", "M-1200 176L-220 176 -187 170C-178 182 -162 190 -140 195L-140 210H-1200Z M1200 176L84 176 54 170C46 182 32 190 12 195L12 210H1200Z", .35),
            Fill("Near", "M-1200 210V191Q-900 183 -640 190T-160 191Q-60 187 40 191T640 189T1200 190V210Z"),
            new Shape { Paint = "Near", Line = 5, Form = Form("M-166 194V166 M-166 184H-174V175 M-166 180H-159V171") },
            new Shape { Paint = "Near", Line = 3.5, Form = Form("M4 194V177 M4 187H-1V182") },
            Ground
        };

        private static readonly Shape[] SmallArizona =
        {
            Fill("Far", "M-1200 72V67L-706 66 -696 61 -560 60 -550 66 -300 67 -196 66 -186 60 -112 59 -102 66 118 67 130 63 135 56 147 55 151 61 158 66 200 67 208 61 216 58 268 58 274 63 284 67 430 67 440 62 610 61 620 66 1200 65V72Z"),
            Fill("Mid", "M-1200 72V65Q-800 62 -400 65.5T300 65T900 65.5L1200 64V72Z"),
            SmallGround
        };

        private static readonly Shape[] Rodina =
        {
            Fill("Sky2", "M-1200 208V150Q-700 118 -420 146T-120 142T160 138T600 140T1200 132V208Z"), // непрозрачная подложка, иначе сквозь холм видно солнце
            Fill("Far", "M-1200 208V150Q-700 118 -420 146T-120 142T160 138T600 140T1200 132V208Z", .5),
            Fill("Far", "M-1200 208V160Q-800 140 -460 158T-90 164Q10 146 120 152T600 156T1200 150V208Z"),
            Fill("Sky3", "M-180 184Q-60 170 60 184Z", .7),
            Fill("Mid", Wood(13, x => Valley(x, 128, 160), x => Valley(x, 144, 174), 2.2, 210)),
            Fill("Near", Wood(19, x => Valley(x, 170, 178), x => 194, 2, 210)),
            Ground
        };

        private static readonly Shape[] SmallRodina =
        {
            Fill("Far", "M-1200 72V60Q-1000 50 -800 60T-420 58T-60 60T300 56T700 60T1200 55V72Z"),
            Fill("Mid", Wood(9, x => 59, x => 66, .8, 80)),
            SmallGround
        };

        /// <summary>Формы от дальних к ближним.</summary>
        public static Shape[] Of(bool rodina, bool small)
        {
            return rodina ? small ? SmallRodina : Rodina : small ? SmallArizona : Arizona;
        }

        /// <summary>Где солнце или луна: x, y и радиус. Днём солнце поднимается и опускается, ночью то же делает луна.</summary>
        public static double[] Sun(double hour, bool small)
        {
            var day = hour > 5.5 && hour < 20.5;
            var part = day ? (hour - 5.5) / 15 : (hour < 12 ? hour + 3.5 : hour - 20.5) / 9;
            if (small) return new[] { 188, 62, day ? 13.0 : 9 };
            var up = Math.Sin(Math.PI * part);
            return new[] { -46 + (part - .5) * 24, 160 - 62 * up, day ? 24 - 3 * up : 14 };
        }

        /// <summary>Насколько видны звёзды, от 0 до 1.</summary>
        public static double Dark(double hour) { return Math.Min(1, Math.Max(0, Math.Max(6 - hour, hour - 19.5) / 2)); }

        private static Shape Fill(string paint, string data, double opacity = 1) { return new Shape { Paint = paint, Form = Form(data), Opacity = opacity }; }

        /// <summary>F1 закрашивает и то, что перекрылось: иначе в лесу были бы дыры.</summary>
        private static Geometry Form(string data)
        {
            var g = Geometry.Parse("F1 " + data);
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        private static Geometry Dots(bool above)
        {
            double[][] all =
            {
                new[] { -196, 84, 1.0 }, new[] { -170, 110, .8 }, new[] { -142, 78, 1.2 }, new[] { -118, 88, .8 }, new[] { -88, 84, .9 }, new[] { -34, 80, 1.1 }, new[] { 22, 78, 1.0 }, new[] { 46, 108, .8 },
                new[] { -520, 10, 1.0 }, new[] { -440, 14, .8 }, new[] { -352, 8, 1.1 }, new[] { -262, 13, .8 }, new[] { -150, 9, .9 }, new[] { -60, 14, .8 }, new[] { 54, 8, 1.1 }, new[] { 160, 13, .8 },
                new[] { 262, 9, 1.0 }, new[] { 356, 14, .8 }, new[] { 470, 9, 1.0 }, new[] { -700, 12, 1.0 }, new[] { -840, 9, .8 }, new[] { 640, 12, 1.0 }, new[] { 790, 10, .8 }
            };
            var g = new GeometryGroup();
            foreach (var d in all.Where(d => !above || d[1] < 16)) g.Children.Add(new EllipseGeometry(new System.Windows.Point(d[0], d[1]), d[2], d[2]));
            g.Freeze();
            return g;
        }

        /// <summary>Лес ниже в середине, чтобы был виден горизонт.</summary>
        private static double Valley(double x, double side, double middle)
        {
            var a = Math.Max(0, Math.Min(1, x < 0 ? (-x - 150) / 60 : (x - 30) / 60));
            return middle + (side - middle) * a;
        }

        private static string Wood(double step, Func<double, double> top, Func<double, double> foot, double jump, double bottom)
        {
            var s = new StringBuilder("M-1200 " + N(bottom) + "V" + N(foot(-1200)));
            var i = 0;
            for (var x = -1200.0; x <= 1200; x += step, i++)
            {
                double t = top(x) + i * 37 % 5 * jump, b = foot(x), w = step * (.62 + i * 13 % 4 * .05), k = Math.Max(1, (b - t) / 3);
                s.Append("L" + N(x - w) + N(b) + "L" + N(x - w * .4) + N(b - k) + "H" + N(x - w * .66) + "L" + N(x - w * .22) + N(b - 2 * k) + "H" + N(x - w * .42) + "L" + N(x) + N(t) +
                    "L" + N(x + w * .42) + N(b - 2 * k) + "H" + N(x + w * .22) + "L" + N(x + w * .66) + N(b - k) + "H" + N(x + w * .4) + "L" + N(x + w) + N(b));
            }
            return s + "V" + N(bottom) + "H-1200Z";
        }

        private static string N(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture) + " "; }
    }
}
