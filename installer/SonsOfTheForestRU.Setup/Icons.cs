using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

using Color = System.Windows.Media.Color;
using Path = System.Windows.Shapes.Path;

namespace SonsOfTheForestRU.Setup;

/// <summary>Crisp vector icons rendered via WPF StreamGeometry (resolution-independent at any DPI).</summary>
internal static class Icons
{
    public const string GitHub =
        "M12,1.27a11,11,0,0,0-3.48,21.46c.55.09.73-.28.73-.55v-1.84c-3.03.64-3.67-1.46-3.67-1.46-.55-1.29-1.28-1.65-1.28-1.65-.92-.65.1-.65.1-.65,1.1,0,1.73,1.1,1.73,1.1.92,1.65,2.57,1.2,3.21.92a2.16,2.16,0,0,1,.64-1.47c-2.47-.27-5.04-1.19-5.04-5.5,0-1.1.46-2.1,1.2-2.84a3.76,3.76,0,0,1,0-2.93s.91-.28,3.11,1.1c1.8-.49,3.7-.49,5.5,0,2.1-1.38,3.02-1.1,3.02-1.1a3.76,3.76,0,0,1,0,2.93c.83.74,1.2,1.74,1.2,2.94,0,4.21-2.57,5.13-5.04,5.4.45.37.82.92.82,2.02v3.03c0,.27.1.64.73.55A11,11,0,0,0,12,1.27";

    public const string Discord =
        "M20.317,4.37a19.791,19.791,0,0,0-4.885-1.515.074.074,0,0,0-.079.037c-.21.375-.444.864-.608,1.25a18.27,18.27,0,0,0-5.487,0,12.64,12.64,0,0,0-.617-1.25.077.077,0,0,0-.079-.037A19.736,19.736,0,0,0,3.677,4.37a.07.07,0,0,0-.032.027C.533,9.046-.32,13.58.099,18.057a.082.082,0,0,0,.031.057,19.9,19.9,0,0,0,5.993,3.03.078.078,0,0,0,.084-.028,14.09,14.09,0,0,0,1.226-1.994.076.076,0,0,0-.041-.106,13.107,13.107,0,0,1-1.872-.892.077.077,0,0,1-.008-.128,10.2,10.2,0,0,0,.372-.292.074.074,0,0,1,.077-.01c3.928,1.793,8.18,1.793,12.062,0a.074.074,0,0,1,.078.01c.12.098.246.198.373.292a.077.077,0,0,1-.006.127,12.299,12.299,0,0,1-1.873.892.077.077,0,0,0-.041.107c.36.698.772,1.362,1.225,1.993a.076.076,0,0,0,.084.028,19.839,19.839,0,0,0,6.002-3.03.077.077,0,0,0,.032-.054c.5-5.177-.838-9.674-3.549-13.66a.061.061,0,0,0-.031-.028ZM8.02,15.33c-1.183,0-2.157-1.085-2.157-2.419,0-1.333.956-2.419,2.157-2.419,1.21,0,2.176,1.096,2.157,2.42,0,1.333-.956,2.418-2.157,2.418Zm7.975,0c-1.183,0-2.157-1.085-2.157-2.419,0-1.333.955-2.419,2.157-2.419,1.21,0,2.176,1.096,2.157,2.42,0,1.333-.946,2.418-2.157,2.418Z";

    public const string Download =
        "M12,3 L12,15 M12,15 L7,10 M12,15 L17,10 M4,19 L20,19";

    public const string Refresh =
        "M21,12 A9,9 0 1,1 18.36,5.64 M21,4 L21,9 L16,9";

    public const string Trash =
        "M4,7 L20,7 M10,11 L10,17 M14,11 L14,17 M6,7 L7,19 A2,2 0 0,0 9,21 L15,21 A2,2 0 0,0 17,19 L18,7 M9,7 L9,4 A1,1 0 0,1 10,3 L14,3 A1,1 0 0,1 15,4 L15,7";

    public const string Folder =
        "M3,6 A2,2 0 0,1 5,4 L9,4 L11,6 L19,6 A2,2 0 0,1 21,8 L21,18 A2,2 0 0,1 19,20 L5,20 A2,2 0 0,1 3,18 Z";

    public const string Check =
        "M5,13 L9.5,17.5 L19,7";

    public const string CheckCircle =
        "M12,2 A10,10 0 1,0 22,12 A10,10 0 0,0 12,2 M8,12.5 L10.8,15.3 L16.2,9.2";

    public const string Alert =
        "M12,3 L21,19 A1,1 0 0,1 20,20.5 L4,20.5 A1,1 0 0,1 3,19 Z M12,9.5 L12,14 M12,17 L12,17.3";

    public const string Shield =
        "M12,2.5 L19.5,5.5 L19.5,11.5 C19.5,16.5 16.2,20.2 12,21.8 C7.8,20.2 4.5,16.5 4.5,11.5 L4.5,5.5 Z M9,12 L11.2,14.2 L15.5,9.5";

    public const string Volume =
        "M4,9.5 L8,9.5 L13,5 L13,19 L8,14.5 L4,14.5 Z M16.5,8.5 A5,5 0 0,1 16.5,15.5 M19,6 A8.5,8.5 0 0,1 19,18";

    public const string Search =
        "M10.5,4 A6.5,6.5 0 1,0 17,10.5 A6.5,6.5 0 0,0 10.5,4 M15.5,15.5 L20.5,20.5";

    public const string ArrowLeft =
        "M19,12 L5,12 M11,6 L5,12 L11,18";

    public const string External =
        "M14,5 L19,5 L19,10 M19,5 L11,13 M16,13 L16,18 A1.5,1.5 0 0,1 14.5,19.5 L6.5,19.5 A1.5,1.5 0 0,1 5,18 L5,10 A1.5,1.5 0 0,1 6.5,8.5 L11,8.5";

    public const string Close =
        "M6,6 L18,18 M18,6 L6,18";

    public const string Minimize =
        "M5,12 L19,12";

    public const string Pine =
        "M12,2 L17.5,9.5 L14.5,9.5 L19,15.5 L15,15.5 L20,21 L4,21 L9,15.5 L5,15.5 L9.5,9.5 L6.5,9.5 Z";

    public const string Image =
        "M4,5 A2,2 0 0,1 6,3 L18,3 A2,2 0 0,1 20,5 L20,19 A2,2 0 0,1 18,21 L6,21 A2,2 0 0,1 4,19 Z M4,16 L9,11 L13,15 L16,12 L20,16 M9,8.5 A1.5,1.5 0 1,0 9,8.51";

    public const string Film =
        "M3,5 A2,2 0 0,1 5,3 L19,3 A2,2 0 0,1 21,5 L21,19 A2,2 0 0,1 19,21 L5,21 A2,2 0 0,1 3,19 Z M7,3 L7,21 M17,3 L17,21 M3,9 L7,9 M3,15 L7,15 M17,9 L21,9 M17,15 L21,15 M10.5,9.5 L15,12 L10.5,14.5 Z";

    public const string Layers =
        "M12,3 L21,8 L12,13 L3,8 Z M3,12.5 L12,17.5 L21,12.5 M3,16.5 L12,21.5 L21,16.5";

    public static UIElement Stroke(string data, double size, Color color, double thickness = 1.8)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        var vb = new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = new Canvas
            {
                Width = 24,
                Height = 24,
                Children =
                {
                    new Path
                    {
                        Data = g,
                        Stroke = Theme.Brush(color),
                        StrokeThickness = thickness,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round,
                        StrokeLineJoin = PenLineJoin.Round
                    }
                }
            }
        };
        return vb;
    }

    public static UIElement Fill(string data, double size, Color color)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = new Canvas
            {
                Width = 24,
                Height = 24,
                Children =
                {
                    new Path { Data = g, Fill = Theme.Brush(color) }
                }
            }
        };
    }
}
