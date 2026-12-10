using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using LinearGradientBrush = System.Windows.Media.LinearGradientBrush;
using RadialGradientBrush = System.Windows.Media.RadialGradientBrush;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Layered, hover-animated game launcher button with crisp vector icon, subtle top inner rim light, and ambient glow.
/// </summary>
internal class ForestButton : Border
{
    public enum Kind { PrimaryCrimson, SecondaryMoss, DangerOutline, GhostGlass, WindowChrome, WindowClose }

    public event EventHandler Click;

    private readonly Kind _kind;
    private readonly Border _innerSheen;
    private readonly StackPanel _contentRow;
    private readonly TextBlock _label;
    private readonly ContentControl _iconHost;
    private readonly SolidColorBrush _bgBrush;
    private readonly SolidColorBrush _borderBrush;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly DropShadowEffect _glow;
    private bool _pressed;
    private string _iconData;
    private bool _iconFilled;
    private double _iconSize = 15;

    public string Text
    {
        get => _label.Text;
        set
        {
            _label.Text = value;
            _label.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public ForestButton(Kind kind, string text, string iconData = null, bool iconFilled = false, double height = 44, double fontSize = 12.5)
    {
        _kind = kind;
        _iconData = iconData;
        _iconFilled = iconFilled;
        Height = height;
        CornerRadius = new CornerRadius(kind is Kind.WindowChrome or Kind.WindowClose ? 7 : 8);
        Cursor = Cursors.Hand;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _scale;
        SnapsToDevicePixels = true;

        var (bg, _, bd, _, fg) = Palette();
        _bgBrush = new SolidColorBrush(bg);
        _borderBrush = new SolidColorBrush(bd);
        Background = _bgBrush;
        BorderBrush = _borderBrush;
        BorderThickness = new Thickness(1);

        if (kind == Kind.PrimaryCrimson)
        {
            _glow = new DropShadowEffect { Color = Theme.Crimson, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.28 };
            Effect = _glow;
        }
        else if (kind == Kind.SecondaryMoss)
        {
            _glow = new DropShadowEffect { Color = Theme.Moss, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.20 };
            Effect = _glow;
        }

        _iconHost = new ContentControl
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = string.IsNullOrEmpty(text) ? new Thickness(0) : new Thickness(0, 0, 9, 0)
        };
        _label = new TextBlock
        {
            Text = text,
            FontFamily = kind is Kind.PrimaryCrimson or Kind.SecondaryMoss ? Theme.HeadingFont : Theme.BodyFont,
            FontSize = fontSize,
            FontWeight = kind is Kind.PrimaryCrimson or Kind.SecondaryMoss ? FontWeights.SemiBold : FontWeights.Medium,
            Foreground = Theme.Brush(fg),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible
        };

        _contentRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = string.IsNullOrEmpty(text) ? new Thickness(0) : new Thickness(14, 0, 14, 0)
        };
        if (iconData != null) _contentRow.Children.Add(_iconHost);
        _contentRow.Children.Add(_label);

        _innerSheen = new Border
        {
            CornerRadius = new CornerRadius(Math.Max(CornerRadius.TopLeft - 1, 0)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = Theme.Brush(kind is Kind.PrimaryCrimson or Kind.SecondaryMoss
                ? Color.FromArgb(62, 255, 255, 255)
                : Color.FromArgb(24, 255, 255, 255)),
            Child = _contentRow
        };
        Child = _innerSheen;

        RebuildIcon(fg);

        IsEnabledChanged += (_, _) => ApplyVisualState(false);
        MouseEnter += (_, _) => ApplyVisualState(true);
        MouseLeave += (_, _) => { _pressed = false; AnimateScale(1.0); ApplyVisualState(false); };
        MouseLeftButtonDown += (_, e) =>
        {
            if (!IsEnabled) return;
            _pressed = true;
            AnimateScale(0.985);
            CaptureMouse();
            e.Handled = true;
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_pressed) return;
            _pressed = false;
            ReleaseMouseCapture();
            AnimateScale(1.0);
            if (IsEnabled && IsMouseOver) Click?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
    }

    public void SetIcon(string iconData, bool filled = false, double size = 15)
    {
        _iconData = iconData;
        _iconFilled = filled;
        _iconSize = size;
        var (_, _, _, _, fg) = Palette();
        RebuildIcon(IsEnabled ? fg : Theme.Muted);
    }

    private void RebuildIcon(Color fg)
    {
        if (string.IsNullOrEmpty(_iconData)) { _iconHost.Content = null; return; }
        _iconHost.Content = _iconFilled
            ? Icons.Fill(_iconData, _iconSize, fg)
            : Icons.Stroke(_iconData, _iconSize, fg, _kind is Kind.WindowChrome or Kind.WindowClose ? 1.7 : 1.9);
    }

    private (Color bg, Color bgHover, Color bd, Color bdHover, Color fg) Palette() => _kind switch
    {
        Kind.PrimaryCrimson => (
            Color.FromRgb(166, 26, 22), Color.FromRgb(204, 36, 30),
            Color.FromArgb(200, 238, 86, 76), Color.FromArgb(240, 255, 118, 108),
            Color.FromRgb(250, 245, 240)),
        Kind.SecondaryMoss => (
            Color.FromRgb(56, 98, 50), Color.FromRgb(74, 128, 66),
            Color.FromArgb(190, 134, 198, 112), Color.FromArgb(240, 166, 224, 146),
            Color.FromRgb(242, 248, 238)),
        Kind.DangerOutline => (
            Color.FromArgb(150, 38, 16, 15), Color.FromArgb(215, 76, 22, 19),
            Color.FromArgb(155, 178, 56, 46), Color.FromArgb(230, 232, 68, 56),
            Color.FromRgb(240, 186, 178)),
        Kind.WindowChrome => (
            Color.FromArgb(95, 16, 24, 19), Color.FromArgb(185, 32, 46, 37),
            Color.FromArgb(75, 120, 144, 126), Color.FromArgb(150, 168, 194, 172),
            Theme.Fog),
        Kind.WindowClose => (
            Color.FromArgb(95, 16, 24, 19), Color.FromArgb(225, 178, 32, 26),
            Color.FromArgb(75, 120, 144, 126), Color.FromArgb(220, 236, 78, 68),
            Theme.Fog),
        _ => ( // GhostGlass
            Color.FromArgb(135, 18, 28, 22), Color.FromArgb(195, 30, 44, 35),
            Color.FromArgb(100, 124, 148, 130), Color.FromArgb(180, 172, 198, 178),
            Theme.Bone)
    };

    private void ApplyVisualState(bool hover)
    {
        var (bg, bgH, bd, bdH, fg) = Palette();
        if (!IsEnabled)
        {
            _bgBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _borderBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _bgBrush.Color = Color.FromArgb(100, 20, 26, 22);
            _borderBrush.Color = Color.FromArgb(55, 92, 106, 95);
            _label.Foreground = Theme.Brush(Theme.Muted);
            RebuildIcon(Theme.Muted);
            Opacity = 0.65;
            if (_glow != null) _glow.Opacity = 0;
            return;
        }

        Opacity = 1.0;
        var dur = TimeSpan.FromMilliseconds(160);
        _bgBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(hover ? bgH : bg, dur));
        _borderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(hover ? bdH : bd, dur));
        var activeFg = hover && _kind == Kind.WindowClose ? Colors.White : fg;
        _label.Foreground = Theme.Brush(activeFg);
        RebuildIcon(activeFg);
        if (_glow != null)
        {
            double targetOp = _kind == Kind.PrimaryCrimson ? (hover ? 0.56 : 0.28) : (hover ? 0.42 : 0.20);
            _glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(targetOp, dur));
        }
    }

    private void AnimateScale(double s)
    {
        var dur = TimeSpan.FromMilliseconds(90);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(s, dur));
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(s, dur));
    }
}

/// <summary>Smooth animated pill toggle switch for enabling/disabling Russian voice-over.</summary>
internal class ForestToggle : Border
{
    public event EventHandler CheckedChanged;

    private bool _isChecked = true;
    private readonly SolidColorBrush _trackBg;
    private readonly SolidColorBrush _trackBorder;
    private readonly TranslateTransform _knobX = new(22, 0);
    private readonly DropShadowEffect _knobGlow;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            UpdateVisual(true);
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetCheckedSilent(bool value)
    {
        _isChecked = value;
        UpdateVisual(false);
    }

    public ForestToggle()
    {
        Width = 48;
        Height = 26;
        CornerRadius = new CornerRadius(13);
        BorderThickness = new Thickness(1);
        Cursor = Cursors.Hand;

        _trackBg = new SolidColorBrush(Theme.Moss);
        _trackBorder = new SolidColorBrush(Theme.MossBright);
        Background = _trackBg;
        BorderBrush = _trackBorder;

        _knobGlow = new DropShadowEffect { Color = Theme.MossBright, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.55 };
        var knob = new Ellipse
        {
            Width = 16,
            Height = 16,
            Fill = Theme.Brush(Color.FromRgb(244, 246, 238)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 0, 0),
            RenderTransform = _knobX,
            Effect = _knobGlow
        };
        Child = knob;

        SizeChanged += (_, _) =>
        {
            CornerRadius = new CornerRadius(ActualHeight / 2.0);
            double ks = Math.Max(12, ActualHeight - 6);
            knob.Width = ks;
            knob.Height = ks;
            UpdateVisual(false);
        };

        MouseLeftButtonUp += (_, e) =>
        {
            if (!IsEnabled) return;
            IsChecked = !IsChecked;
            e.Handled = true;
        };
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1.0 : 0.45;
    }

    private void UpdateVisual(bool animate)
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        double targetX = _isChecked ? Math.Max(0, w - h) : 0;
        var targetBg = _isChecked ? Theme.Moss : Color.FromArgb(190, 32, 40, 35);
        var targetBd = _isChecked ? Theme.MossBright : Theme.BorderSubtle;
        double targetGlow = _isChecked ? 0.55 : 0.0;

        if (!animate)
        {
            _knobX.BeginAnimation(TranslateTransform.XProperty, null);
            _knobX.X = targetX;
            _trackBg.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _trackBg.Color = targetBg;
            _trackBorder.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _trackBorder.Color = targetBd;
            _knobGlow.Opacity = targetGlow;
            return;
        }

        var dur = TimeSpan.FromMilliseconds(200);
        _knobX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, dur) { EasingFunction = Theme.SmoothEase });
        _trackBg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBg, dur));
        _trackBorder.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetBd, dur));
        _knobGlow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(targetGlow, dur));
    }
}

/// <summary>Custom dark-forest checkbox for uninstall options.</summary>
internal class ForestCheckBox : StackPanel
{
    public event EventHandler CheckedChanged;

    private bool _checked;
    private readonly Border _box;
    private readonly UIElement _checkIcon;

    public bool IsChecked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            UpdateVisual();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public ForestCheckBox(string labelText, string subText = null)
    {
        Orientation = Orientation.Horizontal;
        Cursor = Cursors.Hand;

        _checkIcon = Icons.Stroke(Icons.Check, 12, Colors.White, 2.4);
        _checkIcon.Visibility = Visibility.Collapsed;

        _box = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(5),
            Background = Theme.Brush(Theme.InputBg),
            BorderBrush = Theme.Brush(Theme.BorderSubtle),
            BorderThickness = new Thickness(1.2),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 11, 0),
            Child = _checkIcon
        };

        var texts = new StackPanel { Orientation = Orientation.Vertical };
        texts.Children.Add(new TextBlock
        {
            Text = labelText,
            FontFamily = Theme.BodyFont,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Foreground = Theme.Brush(Theme.Bone),
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrEmpty(subText))
        {
            texts.Children.Add(new TextBlock
            {
                Text = subText,
                FontFamily = Theme.MonoFont,
                FontSize = 10.5,
                Foreground = Theme.Brush(Theme.Ash),
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        Children.Add(_box);
        Children.Add(texts);

        MouseLeftButtonUp += (_, _) => IsChecked = !IsChecked;
    }

    private void UpdateVisual()
    {
        _box.Background = Theme.Brush(_checked ? Theme.Crimson : Theme.InputBg);
        _box.BorderBrush = Theme.Brush(_checked ? Theme.CrimsonBright : Theme.BorderSubtle);
        _checkIcon.Visibility = _checked ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>
/// Atmospheric glowing progress bar with smooth animated fill and continuous cinematic light-sweep shimmer.
/// </summary>
internal class ForestProgressBar : Border
{
    private readonly Border _fill;
    private readonly Rectangle _shimmer;
    private readonly TranslateTransform _shimmerX = new(-120, 0);
    private double _value;

    public double Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, 0, 100);
            UpdateWidth(true);
        }
    }

    public void SetValueImmediate(double value)
    {
        _value = Math.Clamp(value, 0, 100);
        UpdateWidth(false);
    }

    public ForestProgressBar()
    {
        Height = 12;
        CornerRadius = new CornerRadius(6);
        Background = Theme.Brush(Color.FromArgb(220, 9, 14, 11));
        BorderBrush = Theme.Brush(Color.FromArgb(95, 116, 142, 122));
        BorderThickness = new Thickness(1);
        ClipToBounds = true;

        var grid = new Grid();
        _fill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 0,
            CornerRadius = new CornerRadius(5),
            Background = Theme.HorizontalGradient(
                (0.0, Color.FromRgb(124, 20, 18)),
                (0.65, Color.FromRgb(208, 36, 30)),
                (1.0, Color.FromRgb(242, 84, 62))),
            Effect = new DropShadowEffect { Color = Theme.CrimsonBright, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.65 }
        };

        _shimmer = new Rectangle
        {
            Width = 90,
            HorizontalAlignment = HorizontalAlignment.Left,
            Fill = Theme.HorizontalGradient(
                (0.0, Color.FromArgb(0, 255, 255, 255)),
                (0.5, Color.FromArgb(105, 255, 235, 225)),
                (1.0, Color.FromArgb(0, 255, 255, 255))),
            RenderTransform = _shimmerX,
            IsHitTestVisible = false
        };

        var fillHost = new Grid { ClipToBounds = true };
        fillHost.Children.Add(_fill);
        fillHost.Children.Add(_shimmer);
        grid.Children.Add(fillHost);
        Child = grid;

        SizeChanged += (_, _) => UpdateWidth(false);
        Loaded += (_, _) => StartShimmer();
    }

    private void StartShimmer()
    {
        var anim = new DoubleAnimation(-100, 420, TimeSpan.FromMilliseconds(1650))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        _shimmerX.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void UpdateWidth(bool animate)
    {
        double maxW = Math.Max(ActualWidth - 2, 0);
        if (maxW <= 0) maxW = 356;
        double target = maxW * (_value / 100.0);
        if (!animate)
        {
            _fill.BeginAnimation(WidthProperty, null);
            _fill.Width = target;
        }
        else
        {
            _fill.BeginAnimation(WidthProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(220)) { EasingFunction = Theme.SmoothEase });
        }
    }
}

/// <summary>
/// Lightweight drifting forest dust motes / misty spores animation over the hero artwork.
/// </summary>
internal class AmbientSporesLayer : Canvas
{
    private readonly record struct Spore(Ellipse Visual, double BaseX, double Y, double Speed, double Amp, double Phase);
    private readonly List<Spore> _spores = new();
    private readonly DispatcherTimer _timer;
    private double _time;

    public AmbientSporesLayer(double width, double height, int count = 20)
    {
        Width = width;
        Height = height;
        IsHitTestVisible = false;
        ClipToBounds = true;

        var rnd = new Random(4207);
        for (int i = 0; i < count; i++)
        {
            double sz = 2.0 + rnd.NextDouble() * 3.4;
            bool warm = i % 5 == 0;
            var c = warm
                ? Color.FromArgb((byte)(48 + rnd.Next(50)), 235, 110, 88)
                : Color.FromArgb((byte)(38 + rnd.Next(52)), 184, 214, 186);

            var dot = new Ellipse
            {
                Width = sz,
                Height = sz,
                Fill = Theme.Brush(c),
                Effect = sz > 3.5 ? new BlurEffect { Radius = 2.2 } : null
            };
            double x = 20 + rnd.NextDouble() * (width - 40);
            double y = rnd.NextDouble() * height;
            SetLeft(dot, x);
            SetTop(dot, y);
            Children.Add(dot);
            _spores.Add(new Spore(dot, x, y, 7.0 + rnd.NextDouble() * 14.0, 8.0 + rnd.NextDouble() * 16.0, rnd.NextDouble() * Math.PI * 2));
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    private void Tick()
    {
        _time += 0.04;
        for (int i = 0; i < _spores.Count; i++)
        {
            var s = _spores[i];
            double ny = s.Y - s.Speed * 0.04;
            if (ny < -8) ny = Height + 8;
            double nx = s.BaseX + Math.Sin(_time * 0.9 + s.Phase) * s.Amp;
            SetLeft(s.Visual, nx);
            SetTop(s.Visual, ny);
            _spores[i] = s with { Y = ny };
        }
    }
}
