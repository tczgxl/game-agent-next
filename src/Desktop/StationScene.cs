using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameAgent.Desktop;

/// <summary>Original 16:9 fixture. Only the fixture pixels, never a desktop capture, feed the light sensor.</summary>
internal sealed class StationScene : FrameworkElement
{
    private static readonly Rect Screen = new(0, 0, 1280, 720);
    private static readonly Rect Switch = new(804, 438, 240, 60);
    internal static Region Button { get; } = new(Switch.X / Screen.Width, Switch.Y / Screen.Height,
        Switch.Width / Screen.Width, Switch.Height / Screen.Height);

    private BitmapSource? landscape;
    private int elapsed, oxygen = 40;
    private bool lit;

    internal void Pose(int milliseconds, int oxygen, bool lit)
    {
        elapsed = Math.Max(0, milliseconds);
        this.oxygen = Math.Clamp(oxygen, 0, 100);
        this.lit = lit;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double s = Math.Min(ActualWidth / Screen.Width, ActualHeight / Screen.Height);
        if (s <= 0) return;
        dc.DrawRectangle(Brushes.Black, null, new Rect(RenderSize));
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, (ActualWidth - 1280 * s) / 2, (ActualHeight - 720 * s) / 2));
        dc.PushClip(new RectangleGeometry(Screen));
        dc.DrawImage(landscape ??= BackgroundPlate(), Screen);
        var art = new Plate(dc);
        art.Motion(elapsed / 1000d);
        art.Telemetry(oxygen, lit, elapsed / 1000d);
        dc.Pop();
        dc.Pop();
    }

    // Bake the detailed station and canyon once. A moving frame only repaints lights, dust and gauges.
    private static BitmapSource BackgroundPlate()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var art = new Plate(dc);
            art.Sky();
            art.Valley();
            art.Airlock();
            art.Console();
        }
        var bitmap = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private sealed class Plate(DrawingContext d)
    {
        private static readonly Typeface Face = new(new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        private static readonly Typeface Digits = new(new FontFamily("Bahnschrift, Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        private static Color Rgb(int c, byte a = 255) => Color.FromArgb(a, (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        private static SolidColorBrush Ink(int c, byte a = 255) => new(Rgb(c, a));
        private static LinearGradientBrush Ramp(double angle, params int[] colors)
        {
            var g = new GradientStopCollection();
            for (int i = 0; i < colors.Length; i++) g.Add(new(Rgb(colors[i]), (double)i / (colors.Length - 1)));
            return new(g, angle);
        }
        private void Path(Brush b, string path) => d.DrawGeometry(b, null, Geometry.Parse(path));
        private void Path(int c, string path) => Path(Ink(c), path);
        private void Box(int c, double x, double y, double w, double h, double r = 0, byte a = 255) =>
            d.DrawRoundedRectangle(Ink(c, a), null, new(x, y, w, h), r, r);
        private void Line(int c, double width, double x, double y, double x2, double y2, byte a = 255) =>
            d.DrawLine(new Pen(Ink(c, a), width), new(x, y), new(x2, y2));
        private void Orb(int c, double x, double y, double r, byte a = 255) =>
            d.DrawEllipse(Ink(c, a), null, new(x, y), r, r);
        private void Glow(int c, byte a, double x, double y, double rx, double ry) =>
            d.DrawEllipse(new RadialGradientBrush(Rgb(c, a), Rgb(c, 0)), null, new(x, y), rx, ry);
        private void Type(string text, double x, double y, double size, int color, bool latin = false, bool right = false)
        {
            var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                latin ? Digits : Face, size, Ink(color), 1);
            d.DrawText(t, new(right ? x - t.Width : x, y));
        }

        public void Sky()
        {
            var random = new Random(192);
            d.DrawRectangle(Ramp(88, 0x0A1638, 0x34366A, 0x7D6596, 0xE68C86, 0xFFCC94), null, new(0, 0, 1280, 393));
            Glow(0xB57AFF, 85, 298, 115, 370, 170);
            Glow(0xFF906F, 192, 535, 326, 350, 148);
            for (int i = 0; i < 520; i++)
            {
                double x = random.Next(1280), y = random.Next(302);
                Orb(0xF2F3FF, x, y, .4 + Math.Pow(random.NextDouble(), 6) * 1.1, (byte)random.Next(45, 230));
            }

            // The two halves of the rings pass behind and in front of the planet.
            d.PushTransform(new RotateTransform(-21, 313, 177));
            Glow(0xFFD8F1, 80, 313, 177, 186, 186);
            void Rings()
            {
                foreach (var (radius, width, opacity) in new[] { (220, 1, 100), (207, 6, 105), (197, 3, 130),
                    (187, 10, 133), (177, 2, 235), (168, 4, 88), (151, 1, 100) })
                    d.DrawEllipse(null, new Pen(Ink(0xFFE0C7, (byte)opacity), width), new(313, 177), radius, radius * .21);
            }
            Rings();
            var disc = new EllipseGeometry(new(313, 177), 103, 103);
            d.PushClip(disc);
            d.DrawGeometry(Ramp(32, 0x322B61, 0x6B569B, 0xCB7E94, 0xFFB47F), null, disc);
            for (int i = 0; i < 65; ++i)
            {
                double y = random.Next(73, 280);
                d.DrawEllipse(null, new Pen(Ink(i % 3 == 0 ? 0xFFCBA9 : 0x663767, (byte)random.Next(14, 48)),
                    random.Next(1, 9)), new(309, y - 51), 190, 51);
            }
            d.DrawEllipse(Ink(0x201B52, 124), null, new(278, 140), 119, 124);
            Glow(0xFFC096, 217, 393, 252, 93, 93);
            d.DrawEllipse(null, new Pen(Ink(0xFFDAB3, 190), 3), new(313, 177), 103, 103);
            d.Pop();
            d.PushClip(new RectangleGeometry(new(84, 177, 460, 87)));
            Rings();
            d.Pop();
            d.Pop();
            Orb(0xF5BFAD, 554, 113, 14);
            Orb(0x685580, 550, 110, 13);
            foreach (var (x, y) in new[] { (222, 86), (386, 49), (617, 123), (185, 125), (538, 69), (697, 105) })
            {
                Line(0xFFEED8, 1.1, x - 4, y, x + 4, y, 176);
                Line(0xF2F9FF, 1.1, x, y - 6, x, y + 6, 190);
                Glow(0xC3CFFF, 165, x, y, 11, 11);
            }

            // Long bands of dust across the low sun.
            Glow(0xFFD879, 158, 525, 354, 173, 120);
            Orb(0xFFF5CD, 525, 345, 44);
            for (int i = 0; i < 43; i++)
            {
                int y = random.Next(239, 369), x = random.Next(0, 900);
                d.DrawEllipse(Ink(0xFFD9AD, (byte)random.Next(14, 80)), null, new(x, y), random.Next(10, 194), random.Next(1, 4));
            }
        }

        public void Valley()
        {
            var rand = new Random(74);
            // Wind-sheared strata on the shadow side of each ridge.
            void Ridge(int top, int height, int tint, int light, int bottom)
            {
                Point p = new(-5, top);
                for (int x = 4; x < 1420; x += rand.Next(9, 47))
                {
                    var q = new Point(x, top + rand.Next(height) + Math.Max(0, 105 - Math.Abs(x - 520)) * .4);
                    var facet = new Point(x + (x < 520 ? -30 : 30), q.Y + rand.Next(28, 76));
                    var shape = new StreamGeometry();
                    using (var pen = shape.Open())
                    {
                        pen.BeginFigure(p, true, true);
                        pen.PolyLineTo([q, new(q.X + 2, bottom), new(p.X - 2, bottom)], true, false);
                    }
                    d.DrawGeometry(Ink(tint), null, shape);
                    if ((x < 520) == (p.Y < q.Y))
                    {
                        var scree = new StreamGeometry();
                        using (var side = scree.Open())
                        {
                            side.BeginFigure(p, true, true);
                            side.PolyLineTo([q, facet], true, false);
                        }
                        d.DrawGeometry(Ink(light), null, scree);
                    }
                    p = q;
                }
            }
            Ridge(319, 34, 0xC8737D, 0xF0957A, 413);
            Ridge(340, 45, 0x924B68, 0xDD7067, 438);
            Path(Ramp(88, 0x342C5B, 0x9B4767), "M0 225 L118 261 147 308 201 322 236 360 291 377 317 407 500 469 0 490 Z");
            Path(0xD76067, "M118 261 L147 308 200 322 235 359 191 339 175 358 166 319 86 301 Z");
            Path(0x633960, "M0 294 L65 316 86 354 176 355 206 377 236 386 151 390 0 347 Z");
            Ridge(386, 40, 0x582D51, 0xB65158, 483);
            Glow(0xFF8B55, 207, 525, 388, 288, 71);
            Glow(0xFFEFAB, 128, 525, 364, 162, 13);
            Path(0x3F2341, "M0 359 L143 398 175 397 205 414 300 423 331 451 576 489 0 502 Z");
            // Distant radio telescope.
            Box(0x382542, 258, 336, 9, 109);
            Path(0x382542, "M241 430L259 343 265 343 286 430 278 430 263 383 249 430Z");
            Path(0x402540, "M204 312 Q266 391 307 280 Q256 313 204 312Z");
            Line(0x402540, 1.6, 218, 316, 232, 266);
            Line(0x402540, 1.6, 232, 266, 299, 290);
            Line(0x402540, 3, 232, 266, 259, 328);
            Orb(0x2B1A39, 232, 266, 4);
            for (int i = 0; i < 38; i++)
            {
                int top = rand.Next(412, 459), x = rand.Next(170, 660);
                Box(0x32233F, x, top, rand.Next(11, 51), 92);
                if (i % 4 == 0) Box(0x32233F, x, top - rand.Next(3, 48), 2, 49);
                Box(0xFF9C60, x + 4, top + 6, rand.Next(2, 11), 2);
            }
            // Approaching landing deck.
            Box(0x16152D, 0, 467, 810, 61);
            for (int i = 0; i < 10; i++) Box(0xFFC378, 75 * i, 472, 27, 3);
            d.DrawRectangle(Ramp(86, 0xA97581, 0x4A4164, 0x22233E, 0x10172D), null, new(0, 480, 1280, 240));
            foreach (int y in new[] { 485, 495, 513, 540, 582, 645 })
            {
                Line(0x13132D, 1 + (y - 480) * .02, 0, y, 970, y);
                Line(0xD18B9A, 1.4, 0, y + 3, 860, y + 3, 86);
            }
            for (int i = -4; i < 6; i++) Line(0x171A30, 3, 501 + i * 86, 480, 410 + i * 363, 720, 180);
            Glow(0xFF9359, 150, 511, 489, 192, 65);
            Path(0x141832, "M411 720L571 489 608 489 531 720Z");
            for (int i = 0; i < 8; i++)
            {
                double t = Math.Pow(i / 8d, 2);
                Line(0xFFBD7A, 2 + 6 * t, 578 - t * 131, 493 + 219 * t, 601 - t * 87, 493 + 219 * t);
            }
            Path(0x16142D, "M694 573L1180 555 1280 720 522 720Z");
        }

        public void Airlock()
        {
            // The pressure hatch frames the view. Orange rim lighting picks out the inner bevels.
            Path(0x0B0F24, "M0 0H390L211 43 62 213V440L216 720H0Z");
            Path(0x2F2D4E, "M0 123L114 13H220L162 48 31 212V430L0 395Z");
            Path(0xB9767F, "M60 213L207 41 383 0H425L217 53 66 219V395L60 411Z");
            Path(0xFFAB79, "M204 50L218 46 64 227 63 215Z");
            Path(0x75475E, "M0 451L61 437 223 720H161Z");
            Path(0x172040, "M0 502L40 468 183 720H115Z");
            Line(0xFFC799, 4, 47, 243, 47, 357);
            Glow(0xFE8464, 135, 46, 301, 27, 112);
            for (int i = 0; i < 7; i++) Line(0x101529, 5, 7, 181 + i * 20, 25, 162 + i * 20);
            for (int i = 0; i < 3; i++) Line(0xFFF1B0, 4, 80 + 32 * i, 165 - 38 * i, 107 + 32 * i, 133 - 38 * i);
            Path(0x101429, "M671 0H1280V720H1159L1098 196 929 63Z");
            Path(0x514766, "M742 0L937 46 1115 188 1100 202 925 65 683 0Z");
            Path(0xC18F88, "M673 0L927 63 1092 192 1077 191 922 70 651 0Z");
            Path(0x282943, "M866 0H1053L1163 98 1135 143 959 31Z");
            for (int i = 0; i < 4; i++) Line(0x8CE0FF, 4, 968 + 33 * i, 67 + 26 * i, 995 + 33 * i, 88 + 26 * i);
            Glow(0x57ABE4, 90, 1022, 106, 140, 98);
            for (int i = 0; i < 9; i++)
            {
                int x = 1131 + i * 17;
                Box(0x353552, x, 0, 10, 720);
                Box(0x1E213F, x, 0, 8, 720);
            }
            Path(0x232846, "M1280 30L1180 91V276L1221 318H1280Z");
            Path(0x101729, "M1280 52L1194 102V252L1238 289H1280Z");
            for (int i = 0; i < 6; i++)
                Line(0x394056, 7, 1210, 121 + i * 24, 1279, 86 + i * 24);
            Box(0x121B31, 1179, 351, 94, 16, 2);
            Line(0x696484, 1, 1179, 352, 1273, 352);
            Box(0xFC9E6D, 1230, 360, 33, 2);
            Path(0x71435C, "M1280 460L1165 474 1112 644 1027 720H1280Z");
            Path(0x35334D, "M1280 478L1165 494 1112 644 1027 720H1280Z");
            Line(0xFFB784, 4, 1263, 480, 1218, 487);
            // Dockside railing. Leave the centre of the walkway open.
            for (int i = 0; i < 3; i++)
            {
                int x = 102 + 136 * i;
                Box(0x15172B, x, 422, 11, 82, 3);
                Box(0x824766, x + 8, 423, 3, 79);
                Box(0x14162A, x - 8, 497, 27, 12);
            }
            Line(0x1C1828, 7, 50, 425, 381, 425);
            Line(0xDE8876, 1.8, 50, 421, 381, 421);
            Line(0x1C1828, 3, 50, 458, 381, 458);
            Box(0xF0AF7C, 376, 439, 7, 32, 1);
            Line(0x171428, 6, 256, 504, 149, 562, 160);
            Line(0x171428, 7, 377, 506, 308, 581, 160);
            Line(0x38304E, 2.5, 70, 475, 88, 461);
            Line(0x38304E, 2.5, 88, 504, 105, 488);
            Line(0xFFBE8D, 2, 13, 457, 57, 446);
        }

        public void Console()
        {
            // Backlit industrial canisters capped with locks and retaining bands.
            foreach (int x in new[] { 737, 1049 })
            {
                Box(0x151B2B, x + 21, 170, 46, 32, 5);
                Box(0x504554, x + 29, 159, 30, 12, 2);
                Line(0xFFB58F, 3, x + 30, 160, x + 57, 160);
                d.DrawRoundedRectangle(Ramp(0, 0xFFC290, 0xA56464, 0x32283F, 0x1B2039),
                    new Pen(Ink(0x131B29), 6), new(x, 188, 88, 345), 38, 38);
                Box(0x102239, x + 7, 222, 74, 220, 10);
                d.DrawRoundedRectangle(Ramp(0, 0x45E9DF, 0x1293AC, 0x24577C, 0x101A3F), null,
                    new(x + 11, 228, 66, 191), 6, 6);
                Box(0xC9FFF2, x + 15, 231, 5, 163, 2);
                for (int y = 241; y < 383; y += 9)
                    Box(0xB0FAED, x + 23, y, y % 4 == 0 ? 17 : 8, 1, 0, 130);
                foreach (int y in new[] { 206, 289, 383, 511 })
                {
                    d.DrawRoundedRectangle(Ramp(0, 0xCB8973, 0x594659, 0x1C1E39, 0x0B1122), new Pen(Ink(0x141429), 3),
                        new(x - 6, y, 100, 15), 3, 3);
                    Box(0xF3B187, x - 5, y + 1, 12, 4);
                }
                Glow(0x56F9EB, 115, x + 17, 239, 56, 50);
            }
            // Power cable on the deck.
            var hose = Geometry.Parse("M1208 300C1208 530 1298 605 1150 625C1014 645 985 651 990 766");
            d.DrawGeometry(null, new Pen(Ink(0x0C1024), 29), hose);
            d.DrawGeometry(null, new Pen(Ink(0x34344D), 11), hose);
            d.DrawGeometry(null, new Pen(Ink(0xAE6A72), 2), hose);
            d.DrawEllipse(Ink(0x100E22, 135), null, new(911, 628), 268, 32);
            Path(0x090C1C, "M655 625L690 653H1143L1165 630Z");
            Glow(0x79ADB7, 37, 669, 645, 123, 59);
            Path(0x171A30, "M794 578L802 218 831 185H1009L1046 223V578Z");
            Path(0x46516D, "M803 258V221L834 191H1006L1034 220V245H1006L994 234H849L827 258Z");
            Box(0x061428, 839, 193, 164, 23, 3);
            Box(0x7EDFE7, 851, 200, 140, 8, 3);
            Box(0xEAFFFE, 854, 201, 134, 4, 1);
            Glow(0x57E8FF, 141, 919, 204, 171, 37);
            // Apron, depth plane and instrument housing.
            Path(0x101326, "M692 568L714 548H1100L1170 586V627L1146 649H700L666 615V592Z");
            Path(0x696079, "M692 568L729 557 708 594 669 596Z");
            Path(0x3D4262, "M668 598H1167V615L1140 636H702L668 616Z");
            Path(0x171A31, "M694 594L716 567H1117L1146 595 1119 616H719Z");
            Line(0xE69378, 3, 674, 599, 709, 599);
            Line(0x81C3DA, 2, 1138, 598, 1166, 598);
            Path(0x191B31, "M685 576V337L757 247H1061L1140 293V573L1107 606H721Z");
            Path(Ramp(127, 0xFFAF84, 0xAD6362, 0x483149, 0x372741), "M684 562V335L752 256 789 250 728 329V563Z");
            Path(0x23243A, "M695 519V354L719 333V502Z");
            for (int i = 0; i < 8; i++) Line(0x875568, 2, 699, 362 + 16 * i, 715, 348 + 16 * i);
            Path(Ramp(34, 0xF2B18D, 0xAAA0A0, 0x718799, 0x475672),
                "M725 335L774 249H1070L1120 312V543L1071 590H775L725 546Z");
            Path(0xFFE0AE, "M725 335L774 249H1070L1063 254H779L731 338V543L725 546Z");
            Path(0x47516B, "M1040 249H1071L1120 312V546L1071 589H1022L1057 546 1098 511V355Z");
            Path(0xDB673E, "M725 366L763 361V454L725 459Z");
            Path(0x8C474C, "M1083 358H1120V448H1083Z");
            Line(0x846F7B, 3, 729, 472, 779, 472);
            Line(0x29334D, 3, 1081, 471, 1121, 471);
            foreach (int x in new[] { 741, 1103 })
            {
                foreach (int y in new[] { 344, 531 })
                {
                    Orb(0x34354D, x, y, 6);
                    Line(0x9FA2AB, 1.5, x - 2, y + 2, x + 2, y - 2);
                }
                Box(0x222237, x - 5, 380, 10, 48, 4);
                Box(0xFFCE8A, x - 2, 384, 4, 40, 1);
                Glow(0xFF7C38, 88, x, 399, 27, 50);
            }
            Path(0x5C5B70, "M799 249H1043L1028 270H814Z");
            for (int i = 0; i < 16; i++) Line(0x212D43, 5, 819 + i * 13.4, 263, 826 + i * 13.4, 253);
            Path(0x1C263D, "M756 325L790 285H1059L1090 325V512L1056 546H792L756 512Z");
            Path(Ramp(90, 0x193952, 0x0C1D35, 0x0A1224),
                "M767 330L797 296H1052L1079 330V509L1050 535H797L767 509Z");
            Path(0x1F4860, "M767 330L797 296H1052L1079 330V337H767Z");
            for (int i = 0; i < 49; i++) Line(0x8CFFFF, .6, 770, 342 + i * 3.3, 1076, 342 + i * 3.3, 12);
            Type("A E R O   /   0 3", 804, 310, 15, 0x9DD3DE, true);
            for (int i = 0; i < 5; i++) Line(0x8EE3E2, 4, 997 + i * 10, 323, 1002 + i * 10, 314);
            d.DrawEllipse(Ink(0x153F50), new Pen(Ink(0x63D7CE), 2), new(831, 382), 27, 27);
            Box(0x9BFFF3, 816, 377, 30, 10, 1);
            Box(0x9BFFF3, 826, 367, 10, 30, 1);
            Type("氧气补给站", 876, 363, 29, 0xDEFAF8);
            Line(0x345469, 1, 802, 419, 1044, 419);
            for (int i = 0; i < 9; i++) Box(0x242F4C, 815 + i * 13, 561, 8, 12, 2);
            Type("OXYGEN    /    03", 1043, 558, 14, 0x23344D, true, true);
            Line(0x30314E, 1, 724, 624, 1118, 624);
            for (int i = 0; i < 7; i++)
                Line(0x202138, 5, 883 + i * 12, 616, 891 + i * 12, 606);
            foreach (int x in new[] { 748, 1033 })
            {
                Box(0x0D1624, x, 598, 64, 10, 3);
                Box(0x9BBBE0, x + 4, 601, 56, 3, 1);
            }
        }

        public void Motion(double t)
        {
            double Pulse(double period) => .5 + Math.Sin(t * Math.Tau / period) * .5;
            // Approach beacon and ice motes drifting in the airlock.
            Orb(0xFFAE82, 232, 266, 3, (byte)(87 + 165 * Pulse(1.8)));
            Glow(0xFF785F, (byte)(70 + 169 * Pulse(1.8)), 232, 266, 22, 22);
            Glow(0x89F8FD, (byte)(48 + 86 * Pulse(5)), 914, 205, 178, 60);
            for (int i = 0; i < 30; ++i)
            {
                double x = 109 + (t * (5 + i % 5) + i * 131.9) % 538;
                double y = 219 + i * 94.9 % 320 + Math.Sin(t + i) * 8;
                double alpha = (1 + Math.Sin(t * .87 + i)) * Math.Min(1, Math.Min(x - 109, 647 - x) / 40);
                Orb(0xFFE4AB, x, y, .8 + i % 3 * .4, (byte)(alpha * 89));
            }
            // Passing orbital shuttle above the observatory.
            double cx = (t * 16 + 468) % 1024;
            double cy = 314 - cx * .21;
            if (cx > 369 && cx < 732)
            {
                d.PushOpacity(Math.Min(1, Math.Min(cx - 369, 732 - cx) / 35));
                var tail = new LinearGradientBrush(Rgb(0xFFDFB0, 0), Rgb(0xFFDFB0, 160), 0);
                d.DrawLine(new Pen(tail, 1.5), new(cx - 132, cy + 28), new(cx, cy));
                Glow(0xFFDAB1, 190, cx, cy, 20, 9);
                Orb(0xFFFAEA, cx, cy, 2);
                d.Pop();
            }
        }

        public void Telemetry(int percent, bool ready, double t)
        {
            int ink = ready ? 0x0D3042 : 0x91ADBF;
            if (ready)
                Glow(0x40F5DB, (byte)(125 + 30 * Math.Sin(t * 4)), 924, 468, 173, 65);
            var face = ready ? Ramp(80, 0xB5FFED, 0x64F7CB, 0x43DCBB) : Ramp(84, 0x233C50, 0x1D3046);
            d.DrawRoundedRectangle(face, new Pen(Ink(ready ? 0xD8FFF7 : 0x43607A), 2), Switch, 6, 6);
            Type("补充氧气", 871, 449, 26, ink);
            for (int i = 0; i < 2; i++)
            {
                Line(ink, 3, 837 + 9 * i, 461, 844 + 9 * i, 468);
                Line(ink, 3, 837 + 9 * i, 475, 844 + 9 * i, 468);
            }
            Orb(ink, 1019, 468, 5);
            Type(ready ? "已就绪" : "未就绪", 924 - 23, 507, 15, ready ? 0x82EAD8 : 0x94B5CA);

            bool low = percent <= 20;
            int accent = low ? 0xFFAE6B : 0x87F1E2;
            // Suit HUD sits outside the centre-bottom companion caption lane.
            d.DrawRoundedRectangle(Ink(0x091126, 225), new Pen(Ink(0x96BBD2, 86), 1),
                new(49, 552, 273, 111), 12, 12);
            Box(accent, 49, 579, 3, 58, 1.5);
            Orb(accent, 80, 581, 5);
            Type("氧气储量", 96, 568, 19, 0xD4E3F5);
            Type(low ? "余量偏低" : "供氧正常", 73, 600, 15, low ? accent : 0x96B7C8);
            Type(percent.ToString(CultureInfo.InvariantCulture), 271, 566, 49, accent, true, true);
            Type("%", 277, 591, 21, accent, true);
            if (low) Glow(accent, (byte)(60 + 35 * Math.Sin(t * 5)), 80, 581, 18, 18);
            for (int i = 0; i < 20; i++)
            {
                double x = 73 + i * 11.4;
                Box(0x344058, x, 630, 8.3, 11, 1.5);
                if (i * 5 < percent)
                    Box(accent, x, 630, 8.3 * Math.Min(1, (percent - i * 5) / 5d), 11, 1.5);
            }
        }
    }
}
