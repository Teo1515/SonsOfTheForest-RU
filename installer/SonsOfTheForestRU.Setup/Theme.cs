using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using LinearGradientBrush = System.Windows.Media.LinearGradientBrush;
using RadialGradientBrush = System.Windows.Media.RadialGradientBrush;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Sons of the Forest visual language: deep midnight pine, obsidian frosted glass,
/// muted moss greens, ash greys, and authentic blood-crimson focal accents.
/// </summary>
internal static class Theme
{
    // Core dark forest palette
    public static readonly Color Night = Color.FromRgb(7, 11, 9);
    public static readonly Color DeepForest = Color.FromRgb(11, 18, 14);
    public static readonly Color ObsidianGlass = Color.FromArgb(214, 9, 14, 11);
    public static readonly Color CardBg = Color.FromArgb(148, 15, 23, 18);
    public static readonly Color CardBgHover = Color.FromArgb(182, 20, 31, 24);
    public static readonly Color CardBgDanger = Color.FromArgb(145, 34, 14, 13);
    public static readonly Color InputBg = Color.FromArgb(205, 8, 13, 10);

    // Borders & hairlines
    public static readonly Color BorderSubtle = Color.FromArgb(80, 128, 152, 134);
    public static readonly Color BorderBright = Color.FromArgb(140, 166, 190, 170);
    public static readonly Color BorderCrimson = Color.FromArgb(165, 212, 42, 34);
    public static readonly Color BorderMoss = Color.FromArgb(150, 114, 174, 98);

    // Accents (Sons of the Forest signature blood-red + forest moss)
    public static readonly Color Crimson = Color.FromRgb(212, 36, 30);
    public static readonly Color CrimsonBright = Color.FromRgb(236, 56, 46);
    public static readonly Color CrimsonDark = Color.FromRgb(128, 18, 15);
    public static readonly Color CrimsonDeep = Color.FromRgb(82, 12, 10);

    public static readonly Color Moss = Color.FromRgb(86, 142, 74);
    public static readonly Color MossBright = Color.FromRgb(132, 196, 110);
    public static readonly Color MossDark = Color.FromRgb(42, 74, 38);

    public static readonly Color Amber = Color.FromRgb(232, 174, 68);
    public static readonly Color IceBlue = Color.FromRgb(112, 188, 228);

    // Typography tones
    public static readonly Color Bone = Color.FromRgb(234, 231, 218);
    public static readonly Color Fog = Color.FromRgb(174, 184, 172);
    public static readonly Color Ash = Color.FromRgb(124, 136, 124);
    public static readonly Color Muted = Color.FromRgb(88, 99, 89);

    // Font families (all built into Windows 10/11 with clean Cyrillic support)
    public static readonly FontFamily DisplayFont = new("Impact, Bahnschrift, Segoe UI");
    public static readonly FontFamily HeadingFont = new("Bahnschrift, Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily BodyFont = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static LinearGradientBrush VerticalGradient(Color top, Color bottom)
    {
        var b = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1));
        b.Freeze();
        return b;
    }

    public static LinearGradientBrush HorizontalGradient(params (double offset, Color color)[] stops)
    {
        var gsc = new GradientStopCollection();
        foreach (var (o, c) in stops) gsc.Add(new GradientStop(c, o));
        var b = new LinearGradientBrush(gsc, new Point(0, 0.5), new Point(1, 0.5));
        b.Freeze();
        return b;
    }

    public static CubicEase SmoothEase { get; } = new() { EasingMode = EasingMode.EaseOut };

    public static void AnimateViewIn(UIElement el)
    {
        el.Opacity = 0;
        var tt = new TranslateTransform(0, 12);
        el.RenderTransform = tt;
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = SmoothEase });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = SmoothEase });
    }

    /// <summary>
    /// Fallback procedural dark mysterious forest backdrop rendered purely with WPF vectors and atmospheric gradients,
    /// used when neither assets\background.jpg nor local Steam artwork is available.
    /// </summary>
    public static UIElement CreateProceduralForestBackdrop(double width, double height)
    {
        var canvas = new Canvas { Width = width, Height = height, ClipToBounds = true };

        // Midnight twilight forest sky gradient
        var sky = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(11, 20, 19), 0.0),
                new(Color.FromRgb(19, 34, 28), 0.45),
                new(Color.FromRgb(10, 17, 13), 0.78),
                new(Color.FromRgb(6, 10, 8), 1.0),
            }, new Point(0.3, 0), new Point(0.5, 1))
        };
        canvas.Children.Add(sky);

        // Eerie moonlit clearing mist glow
        var mist = new Ellipse
        {
            Width = 520,
            Height = 380,
            Fill = new RadialGradientBrush(Color.FromArgb(62, 130, 176, 158), Color.FromArgb(0, 20, 40, 32))
        };
        Canvas.SetLeft(mist, 70);
        Canvas.SetTop(mist, 40);
        canvas.Children.Add(mist);

        // Distant pine silhouettes (3 parallax depth layers)
        var rnd = new Random(1326470);
        void AddTreeLayer(int count, double minH, double maxH, Color color, double baseY)
        {
            var br = Brush(color);
            for (int i = 0; i < count; i++)
            {
                double x = (width * 0.78) * (i / (double)Math.Max(count - 1, 1)) + rnd.Next(-18, 18);
                double h = minH + rnd.NextDouble() * (maxH - minH);
                double w = h * (0.20 + rnd.NextDouble() * 0.09);

                var fig = new PathFigure { StartPoint = new Point(x, baseY - h), IsClosed = true };
                int tiers = 5;
                for (int t = 1; t <= tiers; t++)
                {
                    double ty = baseY - h + h * (t / (double)tiers);
                    double tw = w * (0.28 + 0.72 * (t / (double)tiers));
                    fig.Segments.Add(new LineSegment(new Point(x + tw * 0.5, ty), true));
                    if (t < tiers) fig.Segments.Add(new LineSegment(new Point(x + tw * 0.22, ty - h * 0.04), true));
                }
                fig.Segments.Add(new LineSegment(new Point(x + w * 0.08, baseY), true));
                fig.Segments.Add(new LineSegment(new Point(x - w * 0.08, baseY), true));
                for (int t = tiers; t >= 1; t--)
                {
                    double ty = baseY - h + h * (t / (double)tiers);
                    double tw = w * (0.28 + 0.72 * (t / (double)tiers));
                    if (t < tiers) fig.Segments.Add(new LineSegment(new Point(x - tw * 0.22, ty - h * 0.04), true));
                    fig.Segments.Add(new LineSegment(new Point(x - tw * 0.5, ty), true));
                }
                var geo = new PathGeometry(new[] { fig });
                geo.Freeze();
                canvas.Children.Add(new System.Windows.Shapes.Path { Data = geo, Fill = br });
            }
        }

        AddTreeLayer(18, 220, 340, Color.FromArgb(140, 12, 22, 18), height + 10);
        AddTreeLayer(13, 270, 420, Color.FromArgb(190, 9, 16, 13), height + 15);
        AddTreeLayer(9, 340, 500, Color.FromArgb(235, 6, 11, 9), height + 20);

        // Low ground fog band
        var groundFog = new Rectangle
        {
            Width = width,
            Height = 200,
            Fill = new LinearGradientBrush(Color.FromArgb(0, 70, 102, 86), Color.FromArgb(46, 86, 122, 102), new Point(0, 0), new Point(0, 1))
        };
        Canvas.SetTop(groundFog, height - 260);
        canvas.Children.Add(groundFog);

        return canvas;
    }
}
