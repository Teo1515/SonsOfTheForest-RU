using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using LinearGradientBrush = System.Windows.Media.LinearGradientBrush;
using RadialGradientBrush = System.Windows.Media.RadialGradientBrush;
using Rectangle = System.Windows.Shapes.Rectangle;
using Path = System.IO.Path;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Separate modal window in the exact dark-forest launcher style for user-consented
/// automatic download, SHA-256 verification, and installation of official RedLoader.
/// </summary>
public class RedLoaderWindow : Window
{
    private const double ShellWidth = 540;
    private const double ShellHeight = 508;
    private const double OuterMargin = 18;

    private readonly string _gameDir;
    private readonly string _requiredVersion;
    private readonly string _localArchiveOverride;
    private readonly string _previewMode;

    private Border _shell;
    private Grid _viewHost;
    private ForestButton _btnChromeClose;
    private CancellationTokenSource _cts;
    private bool _busy;

    // Progress controls
    private TextBlock _progPercent;
    private TextBlock _progStage;
    private ForestProgressBar _progBar;
    private TextBlock _progDetail;
    private ForestButton _btnCancelProgress;
    private readonly List<(Border dot, TextBlock text, ContentControl icon)> _progSteps = new();

    public bool InstalledSuccessfully { get; private set; }
    public RedLoaderManager.InspectionResult InstalledResult { get; private set; }

    public RedLoaderWindow(
        string gameDir,
        string requiredVersion = RedLoaderManager.RecommendedVersion,
        string localArchiveOverride = null,
        string previewMode = null)
    {
        _gameDir = gameDir;
        _requiredVersion = string.IsNullOrWhiteSpace(requiredVersion) ? RedLoaderManager.RecommendedVersion : requiredVersion;
        _localArchiveOverride = localArchiveOverride;
        _previewMode = previewMode;

        Title = "Требуется RedLoader — Sons of the Forest RU";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = previewMode != null;
        WindowStartupLocation = previewMode != null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        Width = ShellWidth + OuterMargin * 2;
        Height = ShellHeight + OuterMargin * 2;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

        Content = BuildRoot();

        Closing += (_, e) =>
        {
            if (_busy)
            {
                _cts?.Cancel();
                e.Cancel = true;
            }
        };

        Loaded += (_, _) =>
        {
            if (string.Equals(_previewMode, "progress", StringComparison.OrdinalIgnoreCase))
                ShowProgressPreview();
            else if (string.Equals(_previewMode, "error", StringComparison.OrdinalIgnoreCase))
                ShowErrorView(
                    "Не удалось скачать RedLoader с официального GitHub: сервер не отвечает или отсутствует подключение к интернету (HTTP 503).",
                    animate: false);
            else
                ShowConsentView(animate: false);
        };
    }

    private UIElement BuildRoot()
    {
        var outer = new Grid { Margin = new Thickness(OuterMargin) };

        _shell = new Border
        {
            Width = ShellWidth,
            Height = ShellHeight,
            CornerRadius = new CornerRadius(12),
            Background = Theme.Brush(Theme.Night),
            BorderBrush = Theme.Brush(Color.FromArgb(135, 108, 132, 114)),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 26,
                ShadowDepth = 8,
                Opacity = 0.85
            }
        };

        var clipped = new Grid
        {
            Width = ShellWidth - 2,
            Height = ShellHeight - 2,
            Clip = new RectangleGeometry(new Rect(0, 0, ShellWidth - 2, ShellHeight - 2), 11, 11)
        };

        // 1. Atmospheric dark forest background matching the launcher palette
        clipped.Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(12, 20, 16), 0.0),
                new(Color.FromRgb(9, 14, 11), 0.55),
                new(Color.FromRgb(6, 10, 8), 1.0)
            }, new Point(0.15, 0), new Point(0.85, 1))
        });

        // Subtle emerald mist glow (top-right) & warm crimson rim glow (top-left)
        clipped.Children.Add(new Rectangle
        {
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush(Color.FromArgb(44, 196, 34, 28), Color.FromArgb(0, 12, 10, 10))
            {
                Center = new Point(0.16, 0.14),
                GradientOrigin = new Point(0.16, 0.14),
                RadiusX = 0.50,
                RadiusY = 0.36
            }
        });
        clipped.Children.Add(new Rectangle
        {
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush(Color.FromArgb(32, 92, 146, 84), Color.FromArgb(0, 8, 16, 12))
            {
                Center = new Point(0.85, 0.88),
                GradientOrigin = new Point(0.85, 0.88),
                RadiusX = 0.48,
                RadiusY = 0.40
            }
        });

        // Subtle drifting spores for living forest atmosphere
        clipped.Children.Add(new AmbientSporesLayer(ShellWidth - 2, ShellHeight - 2, 10));

        // 2. Stylized frame accents (crimson top bar + sheen + 4 tactical corner brackets)
        clipped.Children.Add(BuildFrameAccents());

        // 3. Draggable title bar
        clipped.Children.Add(BuildTitleBar());

        // 4. Main view host
        _viewHost = new Grid { Margin = new Thickness(28, 56, 28, 24) };
        clipped.Children.Add(_viewHost);

        _shell.Child = clipped;
        outer.Children.Add(_shell);
        return outer;
    }

    private UIElement BuildFrameAccents()
    {
        var canvas = new Canvas { Width = ShellWidth - 2, Height = ShellHeight - 2, IsHitTestVisible = false };

        var topAccent = new Rectangle
        {
            Width = 260,
            Height = 2,
            Fill = Theme.HorizontalGradient(
                (0.0, Theme.CrimsonBright),
                (0.50, Color.FromArgb(170, 212, 36, 30)),
                (1.0, Color.FromArgb(0, 212, 36, 30)))
        };
        Canvas.SetLeft(topAccent, 18);
        Canvas.SetTop(topAccent, 0);
        canvas.Children.Add(topAccent);

        var sheen = new Rectangle
        {
            Width = ShellWidth - 24,
            Height = 1,
            Fill = Theme.Brush(Color.FromArgb(26, 255, 255, 255))
        };
        Canvas.SetLeft(sheen, 12);
        Canvas.SetTop(sheen, 1);
        canvas.Children.Add(sheen);

        var bracketBrush = Theme.Brush(Color.FromArgb(90, 154, 178, 158));
        void AddCorner(double x, double y, double dx, double dy)
        {
            var g = new PathGeometry(new[]
            {
                new PathFigure(new Point(x + dx, y), new PathSegment[]
                {
                    new LineSegment(new Point(x, y), true),
                    new LineSegment(new Point(x, y + dy), true)
                }, false)
            });
            g.Freeze();
            canvas.Children.Add(new System.Windows.Shapes.Path { Data = g, Stroke = bracketBrush, StrokeThickness = 1.2 });
        }
        double w = ShellWidth - 2, h = ShellHeight - 2;
        AddCorner(10, 10, 10, 10);
        AddCorner(w - 10, 10, -10, 10);
        AddCorner(10, h - 10, 10, -10);
        AddCorner(w - 10, h - 10, -10, -10);

        return canvas;
    }

    private UIElement BuildTitleBar()
    {
        var bar = new Grid
        {
            Height = 44,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent
        };
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24, 2, 0, 0)
        };
        left.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = Theme.Brush(Theme.CrimsonBright),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0),
            Effect = new DropShadowEffect { Color = Theme.CrimsonBright, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.85 }
        });
        left.Children.Add(new TextBlock
        {
            Text = "SONS OF THE FOREST",
            FontFamily = Theme.HeadingFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Color.FromArgb(215, 234, 231, 218)),
            VerticalAlignment = VerticalAlignment.Center
        });
        left.Children.Add(new TextBlock
        {
            Text = "  /  REDLOADER",
            FontFamily = Theme.MonoFont,
            FontSize = 10.5,
            Foreground = Theme.Brush(Theme.Ash),
            VerticalAlignment = VerticalAlignment.Center
        });
        bar.Children.Add(left);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 16, 0)
        };
        right.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = Theme.Brush(Color.FromArgb(115, 14, 22, 17)),
            BorderBrush = Theme.Brush(Color.FromArgb(80, 126, 152, 132)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "v" + RedLoaderManager.RecommendedVersion,
                FontFamily = Theme.MonoFont,
                FontSize = 10.5,
                Foreground = Theme.Brush(Theme.MossBright)
            }
        });

        _btnChromeClose = new ForestButton(ForestButton.Kind.WindowClose, "", Icons.Close, false, 28) { Width = 34 };
        _btnChromeClose.SetIcon(Icons.Close, false, 12);
        _btnChromeClose.Click += (_, _) =>
        {
            if (_busy) _cts?.Cancel();
            else CloseWithResult(false);
        };
        right.Children.Add(_btnChromeClose);
        bar.Children.Add(right);

        return bar;
    }

    // =========================================================================
    // VIEW 1: CONSENT / REQUIREMENT SCREEN («ТРЕБУЕТСЯ REDLOADER»)
    // =========================================================================
    private void ShowConsentView(bool animate = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Title block
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Explanation card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Version & source card
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Buttons

        // Header block with icon badge
        var headRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 16) };
        var badge = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(11),
            Background = Theme.VerticalGradient(Color.FromArgb(205, 146, 26, 22), Color.FromArgb(205, 76, 14, 12)),
            BorderBrush = Theme.Brush(Theme.BorderCrimson),
            BorderThickness = new Thickness(1.2),
            Margin = new Thickness(0, 0, 14, 0),
            Effect = new DropShadowEffect { Color = Theme.Crimson, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.45 },
            Child = Icons.Stroke(Icons.Download, 21, Color.FromRgb(252, 232, 226), 2.1)
        };
        headRow.Children.Add(badge);

        var headTexts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        headTexts.Children.Add(new TextBlock
        {
            Text = "ТРЕБУЕТСЯ REDLOADER",
            FontFamily = Theme.HeadingFont,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone)
        });
        headTexts.Children.Add(new TextBlock
        {
            Text = "Автоматическая установка официального загрузчика модов",
            FontFamily = Theme.BodyFont,
            FontSize = 12,
            Foreground = Theme.Brush(Theme.Fog),
            Margin = new Thickness(0, 2, 0, 0)
        });
        headRow.Children.Add(headTexts);
        Grid.SetRow(headRow, 0);
        root.Children.Add(headRow);

        // Explanation card
        var explainCard = CreateGlassCard(new Thickness(15, 13, 15, 13));
        explainCard.Margin = new Thickness(0, 0, 0, 12);
        var exStack = new StackPanel();
        exStack.Children.Add(new TextBlock
        {
            Text = "ЗАЧЕМ НУЖЕН REDLOADER",
            FontFamily = Theme.HeadingFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 0, 0, 6)
        });
        exStack.Children.Add(new TextBlock
        {
            Text = "RedLoader — официальный загрузчик модов для Sons of the Forest. Он запускает русскую озвучку в памяти игры, не изменяя оригинальные файлы, звуковые банки и сохранения.",
            FontFamily = Theme.BodyFont,
            FontSize = 12,
            LineHeight = 18,
            Foreground = Theme.Brush(Theme.Bone),
            TextWrapping = TextWrapping.Wrap
        });
        explainCard.Child = exStack;
        Grid.SetRow(explainCard, 1);
        root.Children.Add(explainCard);

        // Version & Official Source Info Card
        var infoCard = CreateGlassCard(new Thickness(15, 13, 15, 13));
        infoCard.Margin = new Thickness(0, 0, 0, 12);
        var infoStack = new StackPanel();
        infoStack.Children.Add(new TextBlock
        {
            Text = "ИНФОРМАЦИЯ ОБ УСТАНОВКЕ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 0, 0, 9)
        });
        infoStack.Children.Add(CreateInfoRow("Устанавливаемая версия", $"RedLoader {RedLoaderManager.RecommendedVersion}", Theme.MossBright));
        infoStack.Children.Add(CreateInfoRow("Официальный источник", "github.com/ToniMacaroni/RedLoader", Theme.Bone, isLink: true));
        infoStack.Children.Add(CreateInfoRow("Размер и целостность", $"{RedLoaderManager.ExpectedArchiveSize / 1048576.0:F1} МБ · Проверка SHA-256", Theme.Fog));
        infoStack.Children.Add(CreateInfoRow("Безопасность", "Моды не затрагиваются · Откат при ошибке", Theme.Fog, isLast: true));
        infoCard.Child = infoStack;
        Grid.SetRow(infoCard, 2);
        root.Children.Add(infoCard);

        // Consent action buttons
        var btns = new StackPanel();
        btns.Children.Add(new TextBlock
        {
            Text = "После установки RedLoader установщик автоматически продолжит установку русской озвучки.",
            FontFamily = Theme.BodyFont,
            FontSize = 11.2,
            Foreground = Theme.Brush(Theme.Ash),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 0, 0, 12)
        });

        var btnRow = new Grid();
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });

        var btnInstall = new ForestButton(ForestButton.Kind.PrimaryCrimson, "УСТАНОВИТЬ REDLOADER", Icons.Download, false, 46, 13);
        btnInstall.SetIcon(Icons.Download, false, 15);
        btnInstall.Click += async (_, _) => await RunInstallAsync();
        Grid.SetColumn(btnInstall, 0);
        btnRow.Children.Add(btnInstall);

        var btnCancel = new ForestButton(ForestButton.Kind.GhostGlass, "Отмена", null, false, 46, 12.5);
        btnCancel.Click += (_, _) => CloseWithResult(false);
        Grid.SetColumn(btnCancel, 2);
        btnRow.Children.Add(btnCancel);

        btns.Children.Add(btnRow);
        Grid.SetRow(btns, 4);
        root.Children.Add(btns);

        SwapView(root, animate);
    }

    // =========================================================================
    // VIEW 2: DOWNLOAD & INSTALLATION PROGRESS SCREEN
    // =========================================================================
    private void BuildProgressView(bool animate = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Progress bar card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4-step pipeline
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Detail strip
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Cancel button

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 14) };
        header.Children.Add(new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = Theme.Brush(Theme.CrimsonBright),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Effect = new DropShadowEffect { Color = Theme.CrimsonBright, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.9 }
        });
        header.Children.Add(new TextBlock
        {
            Text = $"УСТАНОВКА REDLOADER {RedLoaderManager.RecommendedVersion}",
            FontFamily = Theme.HeadingFont,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // Progress card
        var barCard = CreateGlassCard(new Thickness(16, 14, 16, 16));
        barCard.Margin = new Thickness(0, 0, 0, 11);
        var bcStack = new StackPanel();
        var topLine = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        _progStage = new TextBlock
        {
            Text = "Подключение к GitHub...",
            FontFamily = Theme.BodyFont,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Foreground = Theme.Brush(Theme.Fog),
            VerticalAlignment = VerticalAlignment.Bottom,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 74, 2)
        };
        topLine.Children.Add(_progStage);

        _progPercent = new TextBlock
        {
            Text = "0%",
            FontFamily = Theme.HeadingFont,
            FontSize = 27,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        topLine.Children.Add(_progPercent);
        bcStack.Children.Add(topLine);

        _progBar = new ForestProgressBar();
        bcStack.Children.Add(_progBar);
        barCard.Child = bcStack;
        Grid.SetRow(barCard, 1);
        root.Children.Add(barCard);

        // 4-step pipeline card
        var stepsCard = CreateGlassCard(new Thickness(16, 12, 16, 12));
        stepsCard.Margin = new Thickness(0, 0, 0, 11);
        var stepsStack = new StackPanel();
        stepsStack.Children.Add(new TextBlock
        {
            Text = "ЭТАПЫ УСТАНОВКИ REDLOADER",
            FontFamily = Theme.HeadingFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 0, 0, 9)
        });

        string[] titles =
        {
            "Скачивание архива с официального GitHub",
            "Проверка целостности SHA-256 и структуры архива",
            "Безопасная установка RedLoader в папку игры",
            "Повторная проверка совместимости"
        };
        _progSteps.Clear();
        for (int i = 0; i < titles.Length; i++)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, i == titles.Length - 1 ? 0 : 8)
            };
            var iconHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
            var dot = new Border
            {
                Width = 19,
                Height = 19,
                CornerRadius = new CornerRadius(9.5),
                Background = Theme.Brush(Color.FromArgb(140, 22, 30, 25)),
                BorderBrush = Theme.Brush(Theme.BorderSubtle),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                Child = iconHost
            };
            var txt = new TextBlock
            {
                Text = titles[i],
                FontFamily = Theme.BodyFont,
                FontSize = 11.8,
                Foreground = Theme.Brush(Theme.Ash),
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(dot);
            row.Children.Add(txt);
            stepsStack.Children.Add(row);
            _progSteps.Add((dot, txt, iconHost));
        }
        stepsCard.Child = stepsStack;
        Grid.SetRow(stepsCard, 2);
        root.Children.Add(stepsCard);

        // Live transfer / file detail card
        var detailCard = CreateGlassCard(new Thickness(14, 10, 14, 10));
        var dStack = new StackPanel();
        dStack.Children.Add(new TextBlock
        {
            Text = "СОСТОЯНИЕ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _progDetail = new TextBlock
        {
            Text = "Инициализация...",
            FontFamily = Theme.MonoFont,
            FontSize = 11.2,
            Foreground = Theme.Brush(Theme.Bone),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        dStack.Children.Add(_progDetail);
        detailCard.Child = dStack;
        Grid.SetRow(detailCard, 3);
        root.Children.Add(detailCard);

        // Cancel button
        _btnCancelProgress = new ForestButton(ForestButton.Kind.GhostGlass, "Отмена", null, false, 38, 12);
        _btnCancelProgress.Click += (_, _) =>
        {
            _btnCancelProgress.IsEnabled = false;
            _btnCancelProgress.Text = "Отмена и откат...";
            _cts?.Cancel();
        };
        Grid.SetRow(_btnCancelProgress, 5);
        root.Children.Add(_btnCancelProgress);

        SwapView(root, animate);
        UpdateProgressSteps(0);
    }

    private void UpdateProgressSteps(int activeIndex)
    {
        for (int i = 0; i < _progSteps.Count; i++)
        {
            var (dot, txt, icon) = _progSteps[i];
            if (i < activeIndex)
            {
                dot.Background = Theme.Brush(Color.FromArgb(180, 44, 86, 40));
                dot.BorderBrush = Theme.Brush(Theme.MossBright);
                icon.Content = Icons.Stroke(Icons.Check, 11, Theme.MossBright, 2.3);
                txt.Foreground = Theme.Brush(Theme.Fog);
                txt.FontWeight = FontWeights.Normal;
            }
            else if (i == activeIndex)
            {
                dot.Background = Theme.Brush(Color.FromArgb(190, 148, 24, 20));
                dot.BorderBrush = Theme.Brush(Theme.CrimsonBright);
                icon.Content = new Ellipse { Width = 6, Height = 6, Fill = Theme.Brush(Colors.White) };
                txt.Foreground = Theme.Brush(Theme.Bone);
                txt.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                dot.Background = Theme.Brush(Color.FromArgb(110, 18, 24, 20));
                dot.BorderBrush = Theme.Brush(Theme.BorderSubtle);
                icon.Content = null;
                txt.Foreground = Theme.Brush(Theme.Muted);
                txt.FontWeight = FontWeights.Normal;
            }
        }
    }

    private void ApplyProgress(RedLoaderManager.ProgressInfo info, bool immediate = false)
    {
        _progStage.Text = info.StageTitle;
        _progPercent.Text = $"{Math.Clamp((int)Math.Round(info.Percent), 0, 100)}%";
        if (immediate) _progBar.SetValueImmediate(info.Percent);
        else _progBar.Value = info.Percent;
        _progDetail.Text = info.DetailText;
        UpdateProgressSteps(info.StageIndex);
    }

    private void ShowProgressPreview()
    {
        BuildProgressView(animate: false);
        ApplyProgress(new RedLoaderManager.ProgressInfo(
            0,
            "Скачивание RedLoader 0.8.6 с GitHub",
            46,
            "16.1 / 35.1 МБ  ·  github.com/ToniMacaroni/RedLoader"), immediate: true);
    }

    // =========================================================================
    // VIEW 3: ERROR & SAFE ROLLBACK SCREEN
    // =========================================================================
    private void ShowErrorView(string message, bool animate = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Error card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Rollback confirmation card
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Buttons

        var headRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 16) };
        var badge = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(11),
            Background = Theme.Brush(Color.FromArgb(200, 74, 18, 16)),
            BorderBrush = Theme.Brush(Theme.BorderCrimson),
            BorderThickness = new Thickness(1.2),
            Margin = new Thickness(0, 0, 14, 0),
            Child = Icons.Stroke(Icons.Alert, 22, Theme.CrimsonBright, 2.1)
        };
        headRow.Children.Add(badge);

        var headTexts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        headTexts.Children.Add(new TextBlock
        {
            Text = "ОШИБКА УСТАНОВКИ REDLOADER",
            FontFamily = Theme.HeadingFont,
            FontSize = 18.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone)
        });
        headTexts.Children.Add(new TextBlock
        {
            Text = "Установку не удалось завершить — выполнен безопасный откат",
            FontFamily = Theme.BodyFont,
            FontSize = 11.8,
            Foreground = Theme.Brush(Color.FromRgb(236, 186, 178)),
            Margin = new Thickness(0, 2, 0, 0)
        });
        headRow.Children.Add(headTexts);
        Grid.SetRow(headRow, 0);
        root.Children.Add(headRow);

        // Error detail card
        var errCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Theme.Brush(Theme.CardBgDanger),
            BorderBrush = Theme.Brush(Theme.BorderCrimson),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(15, 13, 15, 13),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var eStack = new StackPanel();
        eStack.Children.Add(new TextBlock
        {
            Text = "ПРИЧИНА ОШИБКИ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Color.FromRgb(248, 178, 170)),
            Margin = new Thickness(0, 0, 0, 6)
        });
        eStack.Children.Add(new TextBlock
        {
            Text = message,
            FontFamily = Theme.BodyFont,
            FontSize = 12,
            LineHeight = 18,
            Foreground = Theme.Brush(Theme.Bone),
            TextWrapping = TextWrapping.Wrap
        });
        errCard.Child = eStack;
        Grid.SetRow(errCard, 1);
        root.Children.Add(errCard);

        // Rollback guarantee card
        var safeCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Theme.Brush(Color.FromArgb(135, 16, 30, 21)),
            BorderBrush = Theme.Brush(Color.FromArgb(105, 114, 174, 98)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 11, 14, 11)
        };
        var sRow = new StackPanel { Orientation = Orientation.Horizontal };
        sRow.Children.Add(Icons.Stroke(Icons.Shield, 17, Theme.MossBright, 1.9));
        sRow.Children.Add(new TextBlock
        {
            Text = "Все временные и частично скопированные файлы удалены. Оригинальные файлы игры, существующие моды и сохранения не повреждены.",
            FontFamily = Theme.BodyFont,
            FontSize = 11.5,
            LineHeight = 17,
            Foreground = Theme.Brush(Theme.Fog),
            TextWrapping = TextWrapping.Wrap,
            Width = 420,
            Margin = new Thickness(10, 0, 0, 0)
        });
        safeCard.Child = sRow;
        Grid.SetRow(safeCard, 2);
        root.Children.Add(safeCard);

        // Buttons
        var btns = new StackPanel();
        var btnRetry = new ForestButton(ForestButton.Kind.PrimaryCrimson, "ПОВТОРИТЬ УСТАНОВКУ", Icons.Refresh, false, 44, 12.5)
        {
            Margin = new Thickness(0, 0, 0, 9)
        };
        btnRetry.SetIcon(Icons.Refresh, false, 15);
        btnRetry.Click += async (_, _) => await RunInstallAsync();
        btns.Children.Add(btnRetry);

        var bottomRow = new Grid();
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var btnGitHub = new ForestButton(ForestButton.Kind.GhostGlass, "GitHub RedLoader", Icons.GitHub, true, 38, 11.8);
        btnGitHub.SetIcon(Icons.GitHub, true, 14);
        btnGitHub.Click += (_, _) => OpenUrl(RedLoaderManager.OfficialReleasesUrl);
        Grid.SetColumn(btnGitHub, 0);
        bottomRow.Children.Add(btnGitHub);

        var btnCancel = new ForestButton(ForestButton.Kind.GhostGlass, "Отмена", null, false, 38, 11.8);
        btnCancel.Click += (_, _) => CloseWithResult(false);
        Grid.SetColumn(btnCancel, 2);
        bottomRow.Children.Add(btnCancel);

        btns.Children.Add(bottomRow);
        Grid.SetRow(btns, 4);
        root.Children.Add(btns);

        SwapView(root, animate);
    }

    // =========================================================================
    // ASYNC EXECUTION
    // =========================================================================
    private async Task RunInstallAsync()
    {
        if (_busy) return;
        _busy = true;
        _cts = new CancellationTokenSource();
        BuildProgressView();

        var progress = new Progress<RedLoaderManager.ProgressInfo>(info => ApplyProgress(info));
        try
        {
            var result = await RedLoaderManager.InstallAsync(
                _gameDir,
                _requiredVersion,
                progress,
                _cts.Token,
                localArchiveOverride: _localArchiveOverride);

            await Task.Delay(320);
            _busy = false;
            InstalledSuccessfully = true;
            InstalledResult = result;
            CloseWithResult(true);
        }
        catch (OperationCanceledException)
        {
            _busy = false;
            ShowConsentView();
        }
        catch (Exception ex)
        {
            _busy = false;
            ShowErrorView(FormatFriendlyError(ex));
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }
    }

    private static string FormatFriendlyError(Exception ex)
    {
        if (ex is HttpRequestException or TaskCanceledException)
            return "Не удалось скачать RedLoader с официального GitHub. Проверьте подключение к интернету и повторите попытку.\n(" + ex.Message + ")";
        return ex.Message;
    }

    private void CloseWithResult(bool ok)
    {
        try { DialogResult = ok; }
        catch { Close(); }
    }

    // =========================================================================
    // UI HELPERS & SCREENSHOT CAPTURE
    // =========================================================================
    private void SwapView(UIElement view, bool animate)
    {
        _viewHost.Children.Clear();
        _viewHost.Children.Add(view);
        if (animate) Theme.AnimateViewIn(view);
    }

    private static Border CreateGlassCard(Thickness padding) => new()
    {
        CornerRadius = new CornerRadius(10),
        Background = Theme.Brush(Theme.CardBg),
        BorderBrush = Theme.Brush(Theme.BorderSubtle),
        BorderThickness = new Thickness(1),
        Padding = padding
    };

    private static UIElement CreateInfoRow(string label, string value, Color valueColor, bool isLink = false, bool isLast = false)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, isLast ? 0 : 8) };
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = Theme.BodyFont,
            FontSize = 11.8,
            Foreground = Theme.Brush(Theme.Ash),
            VerticalAlignment = VerticalAlignment.Center
        });
        var valBlock = new TextBlock
        {
            Text = value,
            FontFamily = isLink ? Theme.MonoFont : Theme.BodyFont,
            FontSize = isLink ? 11 : 11.8,
            FontWeight = FontWeights.Medium,
            Foreground = Theme.Brush(valueColor),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (isLink)
        {
            valBlock.Cursor = System.Windows.Input.Cursors.Hand;
            valBlock.TextDecorations = TextDecorations.Underline;
            valBlock.MouseLeftButtonUp += (_, _) => OpenUrl(RedLoaderManager.OfficialRepoUrl);
        }
        row.Children.Add(valBlock);
        return row;
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    public void CaptureAndClose(string outputPath, double? dpiOverride = null)
    {
        Topmost = true;
        Loaded += (_, _) =>
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                try
                {
                    var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    var src = PresentationSource.FromVisual(this);
                    double dpiX = dpiOverride ?? (src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0);
                    double dpiY = dpiOverride ?? (src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0);
                    int pxW = (int)Math.Round(ShellWidth * dpiX);
                    int pxH = (int)Math.Round(ShellHeight * dpiY);

                    var savedEffect = _shell.Effect;
                    _shell.Effect = null;
                    _shell.UpdateLayout();
                    try
                    {
                        var dv = new DrawingVisual();
                        using (var dc = dv.RenderOpen())
                        {
                            var vb = new VisualBrush(_shell)
                            {
                                Stretch = Stretch.None,
                                AlignmentX = AlignmentX.Left,
                                AlignmentY = AlignmentY.Top,
                                Viewbox = new Rect(0, 0, ShellWidth, ShellHeight),
                                ViewboxUnits = BrushMappingMode.Absolute
                            };
                            dc.DrawRectangle(vb, null, new Rect(0, 0, ShellWidth, ShellHeight));
                        }
                        var rtb = new RenderTargetBitmap(pxW, pxH, 96 * dpiX, 96 * dpiY, PixelFormats.Pbgra32);
                        rtb.Render(dv);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using var fs = File.Create(outputPath);
                        enc.Save(fs);
                    }
                    finally
                    {
                        _shell.Effect = savedEffect;
                    }
                }
                finally
                {
                    Close();
                }
            };
            t.Start();
        };
    }
}
