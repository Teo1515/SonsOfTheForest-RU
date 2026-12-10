using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using TextBox = System.Windows.Controls.TextBox;
using Image = System.Windows.Controls.Image;
using Path = System.IO.Path;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Frameless AAA game-launcher style installer window for Sons of the Forest Russian Voice Localization.
/// </summary>
public class MainWindow : Window
{
    public const string RepoUrl = "https://github.com/Teo1515/SonsOfTheForest-RU";
    public const string DiscordUrl = "https://discord.gg/8x7QMm8gEN";
    public const string Author = "TEO";
    private static readonly string AppVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.5.1";

    private const double ShellWidth = 1024;
    private const double ShellHeight = 668;
    private const double OuterMargin = 18;
    private const double LeftColWidth = 548;
    private const double RightColWidth = ShellWidth - LeftColWidth;

    private readonly string _packageDir;
    private readonly string _initialScreen;
    private readonly string _redLoaderZipOverride;
    private string _gameDir;
    private bool _autoDetected;
    private bool _busy;
    private string _lastFeedback = "";
    private bool _lastFeedbackError;
    private int _lastInstalledFiles;
    private string _lastInstalledVersion;
    private bool _wasUpdate;

    // Frame & view host
    private Grid _outerRoot;
    private Border _shell;
    private Rectangle _modalDimmer;
    private Grid _viewHost;
    private Border _toastBanner;
    private TextBlock _toastText;

    // Main view live widgets
    private TextBlock _mainStatusPillText;
    private Border _mainStatusPill;
    private Ellipse _mainStatusDot;
    private TextBlock _mainPathText;
    private Border _mainPathSourceBadge;
    private TextBlock _mainPathSourceText;
    private StackPanel _diagList;
    private Border _mainAlertBox;
    private TextBlock _mainAlertText;
    private readonly Dictionary<string, bool> _selectedComponents = new(StringComparer.OrdinalIgnoreCase)
    {
        [Installer.CompVoice] = true,
        [Installer.CompTextures] = true,
        [Installer.CompVideos] = true
    };
    private StackPanel _componentsList;
    private ForestToggle _voiceToggle;
    private TextBlock _voiceStateLabel;
    private ForestToggle _visualToggle;
    private TextBlock _visualStateLabel;
    private ForestButton _btnInstall;
    private ForestButton _btnVerify;
    private ForestButton _btnUninstall;
    private TextBlock _mainLogText;
    private string _lastInstalledSummaryText = "";

    // Progress view live widgets
    private TextBlock _progTitle;
    private TextBlock _progPercent;
    private TextBlock _progStage;
    private ForestProgressBar _progBar;
    private TextBlock _progCurrentFile;
    private TextBlock _progCounter;
    private ForestButton _btnCancelOp;
    private CancellationTokenSource _opCts;
    private readonly List<(Border dot, TextBlock text, ContentControl icon)> _progSteps = new();

    public MainWindow(string gameDir = null, string packageDir = null, string backgroundPath = null, string initialScreen = null, string redLoaderZipOverride = null)
    {
        _packageDir = packageDir ?? Path.Combine(AppContext.BaseDirectory, "package");
        _initialScreen = initialScreen;
        _redLoaderZipOverride = redLoaderZipOverride;

        if (!string.IsNullOrWhiteSpace(gameDir))
        {
            _gameDir = gameDir;
            _autoDetected = false;
        }
        else
        {
            var detected = Installer.FindGame();
            _gameDir = detected ?? "";
            _autoDetected = !string.IsNullOrEmpty(detected);
        }

        Title = $"Sons of the Forest — Русская локализация v{AppVersion}";
        Icon = LoadEmbeddedAppIcon();
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = ShellWidth + OuterMargin * 2;
        Height = ShellHeight + OuterMargin * 2;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

        Content = BuildRoot(backgroundPath);

        Closing += (_, e) =>
        {
            if (_busy) e.Cancel = true;
        };

        Loaded += (_, _) =>
        {
            if (string.Equals(_initialScreen, "folder", StringComparison.OrdinalIgnoreCase))
                ShowFolderSelectView(animate: false);
            else if (string.Equals(_initialScreen, "installing", StringComparison.OrdinalIgnoreCase))
                ShowInstallingPreview();
            else if (string.Equals(_initialScreen, "success", StringComparison.OrdinalIgnoreCase))
                ShowSuccessView(filesCount: Math.Max(Installer.ReadPackageInfo(_packageDir)?.FilesCount ?? 56, 1),
                    version: Installer.ReadPackageInfo(_packageDir)?.Version ?? AppVersion,
                    wasUpdate: false, animate: false);
            else if (string.Equals(_initialScreen, "uninstall", StringComparison.OrdinalIgnoreCase))
                ShowUninstallView(animate: false);
            else
            {
                ShowMainView(animate: false);
                if (!Installer.HasValidPackage(_packageDir))
                    _ = CheckUpdatesUiAsync(allowInteractiveAuth: false);
            }
        };
    }

    private UIElement BuildRoot(string backgroundPath)
    {
        _outerRoot = new Grid { Margin = new Thickness(OuterMargin) };

        _shell = new Border
        {
            Width = ShellWidth,
            Height = ShellHeight,
            CornerRadius = new CornerRadius(12),
            Background = Theme.Brush(Theme.Night),
            BorderBrush = Theme.Brush(Color.FromArgb(120, 96, 118, 102)),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 6,
                Opacity = 0.80
            }
        };

        // Clipped interior so artwork & mist respect rounded frame corners
        var clipped = new Grid
        {
            Width = ShellWidth - 2,
            Height = ShellHeight - 2,
            Clip = new RectangleGeometry(new Rect(0, 0, ShellWidth - 2, ShellHeight - 2), 11, 11)
        };

        // 1. Background artwork layer (real game screenshot -> Steam hero -> procedural forest fallback)
        clipped.Children.Add(BuildBackgroundLayer(backgroundPath));

        // 2. Cinematic lighting, color grading, atmospheric fog & vignette
        clipped.Children.Add(BuildAtmosphereOverlays());

        // 3. Drifting ambient forest spores in the left hero area
        clipped.Children.Add(new AmbientSporesLayer(LeftColWidth + 40, ShellHeight, 22)
        {
            HorizontalAlignment = HorizontalAlignment.Left
        });

        // 4. Two-column main content layout
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftColWidth) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RightColWidth - 2) });

        var leftHero = BuildHeroColumn();
        Grid.SetColumn(leftHero, 0);
        columns.Children.Add(leftHero);

        var rightConsole = BuildRightConsoleShell();
        Grid.SetColumn(rightConsole, 1);
        columns.Children.Add(rightConsole);

        clipped.Children.Add(columns);

        // 5. Custom stylized window chrome overlays (top crimson accent, corner brackets, draggable title bar)
        clipped.Children.Add(BuildStylizedFrameAccents());
        clipped.Children.Add(BuildTitleBar());

        // 6. Subtle modal dimmer when RedLoaderWindow opens centered over MainWindow
        _modalDimmer = new Rectangle
        {
            Fill = Theme.Brush(Color.FromArgb(145, 3, 6, 4)),
            Visibility = Visibility.Collapsed
        };
        clipped.Children.Add(_modalDimmer);

        _shell.Child = clipped;
        _outerRoot.Children.Add(_shell);
        return _outerRoot;
    }

    private UIElement BuildBackgroundLayer(string explicitPath)
    {
        string path = ResolveBackgroundPath(explicitPath);
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();

                var img = new Image
                {
                    Source = bmp,
                    Stretch = Stretch.UniformToFill,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.94
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                return img;
            }
            catch { }
        }

        return Theme.CreateProceduralForestBackdrop(ShellWidth, ShellHeight);
    }

    private static string ResolveBackgroundPath(string explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        var baseDir = AppContext.BaseDirectory;
        foreach (var candidate in new[]
        {
            Path.Combine(baseDir, "assets", "background.jpg"),
            Path.Combine(baseDir, "assets", "background.png"),
            Path.Combine(baseDir, "background.jpg"),
            Path.Combine(baseDir, "background.png")
        })
        {
            if (File.Exists(candidate)) return candidate;
        }

        return Installer.FindLocalSteamArtwork();
    }

    private UIElement BuildAtmosphereOverlays()
    {
        var g = new Grid { IsHitTestVisible = false };

        // Deep pine-emerald color grade to unify shadows & greens
        g.Children.Add(new Rectangle
        {
            Fill = Theme.Brush(Color.FromArgb(62, 7, 22, 14))
        });

        // Cool misty forest shaft from upper-left
        g.Children.Add(new Rectangle
        {
            Fill = new RadialGradientBrush(Color.FromArgb(46, 138, 178, 160), Color.FromArgb(0, 10, 20, 16))
            {
                Center = new Point(0.26, 0.22),
                GradientOrigin = new Point(0.24, 0.16),
                RadiusX = 0.44,
                RadiusY = 0.48
            }
        });

        // Subtle blood-crimson ambient glow behind the game logo
        g.Children.Add(new Rectangle
        {
            Fill = new RadialGradientBrush(Color.FromArgb(56, 188, 26, 20), Color.FromArgb(0, 16, 8, 8))
            {
                Center = new Point(0.18, 0.72),
                GradientOrigin = new Point(0.18, 0.72),
                RadiusX = 0.36,
                RadiusY = 0.30
            }
        });

        // Horizontal atmospheric fog blending left forest into the obsidian right panel
        g.Children.Add(new Rectangle
        {
            Fill = Theme.HorizontalGradient(
                (0.00, Color.FromArgb(64, 5, 9, 7)),
                (0.32, Color.FromArgb(14, 6, 11, 8)),
                (0.49, Color.FromArgb(148, 8, 13, 10)),
                (0.58, Color.FromArgb(228, 8, 13, 10)),
                (1.00, Color.FromArgb(240, 8, 13, 10)))
        });

        // Bottom cinematic shadow scrim for crisp logo & metadata readability
        g.Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(135, 4, 7, 5), 0.00),
                new(Color.FromArgb(0, 4, 7, 5), 0.16),
                new(Color.FromArgb(0, 5, 8, 6), 0.48),
                new(Color.FromArgb(190, 6, 10, 8), 0.76),
                new(Color.FromArgb(244, 5, 8, 6), 1.00)
            }, new Point(0.5, 0), new Point(0.5, 1))
        });

        return g;
    }

    private UIElement BuildStylizedFrameAccents()
    {
        var canvas = new Canvas { Width = ShellWidth - 2, Height = ShellHeight - 2, IsHitTestVisible = false };

        // Top crimson signature hairline fading across header
        var topAccent = new Rectangle
        {
            Width = 340,
            Height = 2,
            Fill = Theme.HorizontalGradient(
                (0.0, Theme.CrimsonBright),
                (0.45, Color.FromArgb(170, 212, 36, 30)),
                (1.0, Color.FromArgb(0, 212, 36, 30)))
        };
        Canvas.SetLeft(topAccent, 18);
        Canvas.SetTop(topAccent, 0);
        canvas.Children.Add(topAccent);

        // Subtle inner top specular highlight
        var sheen = new Rectangle
        {
            Width = ShellWidth - 24,
            Height = 1,
            Fill = Theme.Brush(Color.FromArgb(26, 255, 255, 255))
        };
        Canvas.SetLeft(sheen, 12);
        Canvas.SetTop(sheen, 1);
        canvas.Children.Add(sheen);

        // Tactical corner brackets (subtle HUD detail)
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
            canvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = g,
                Stroke = bracketBrush,
                StrokeThickness = 1.2
            });
        }
        double w = ShellWidth - 2, h = ShellHeight - 2;
        AddCorner(10, 10, 11, 11);
        AddCorner(w - 10, 10, -11, 11);
        AddCorner(10, h - 10, 11, -11);
        AddCorner(w - 10, h - 10, -11, -11);

        return canvas;
    }

    private UIElement BuildTitleBar()
    {
        var bar = new Grid
        {
            Height = 46,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent
        };
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        // Left title tag
        var leftTag = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24, 2, 0, 0)
        };
        leftTag.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = Theme.Brush(Theme.CrimsonBright),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0),
            Effect = new DropShadowEffect { Color = Theme.CrimsonBright, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.85 }
        });
        leftTag.Children.Add(new TextBlock
        {
            Text = "SONS OF THE FOREST",
            FontFamily = Theme.HeadingFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Color.FromArgb(215, 234, 231, 218)),
            VerticalAlignment = VerticalAlignment.Center
        });
        leftTag.Children.Add(new TextBlock
        {
            Text = "  /  RU SETUP",
            FontFamily = Theme.MonoFont,
            FontSize = 10.5,
            Foreground = Theme.Brush(Theme.Ash),
            VerticalAlignment = VerticalAlignment.Center
        });
        bar.Children.Add(leftTag);

        // Right chrome buttons
        var rightControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 16, 0)
        };

        var verPill = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = Theme.Brush(Color.FromArgb(110, 14, 22, 17)),
            BorderBrush = Theme.Brush(Color.FromArgb(70, 126, 152, 132)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = $"v{AppVersion}",
                FontFamily = Theme.MonoFont,
                FontSize = 10.5,
                Foreground = Theme.Brush(Theme.MossBright)
            }
        };
        rightControls.Children.Add(verPill);

        var btnUpdates = new ForestButton(ForestButton.Kind.WindowChrome, "", Icons.Refresh, false, 28)
        {
            Width = 34,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "Проверить обновления на GitHub Releases"
        };
        btnUpdates.SetIcon(Icons.Refresh, false, 12);
        btnUpdates.Click += async (_, _) => await CheckUpdatesUiAsync();
        rightControls.Children.Add(btnUpdates);

        var btnMin = new ForestButton(ForestButton.Kind.WindowChrome, "", Icons.Minimize, false, 28) { Width = 34, Margin = new Thickness(0, 0, 6, 0) };
        btnMin.SetIcon(Icons.Minimize, false, 12);
        btnMin.Click += (_, _) => WindowState = WindowState.Minimized;

        var btnClose = new ForestButton(ForestButton.Kind.WindowClose, "", Icons.Close, false, 28) { Width = 34 };
        btnClose.SetIcon(Icons.Close, false, 12);
        btnClose.Click += (_, _) => Close();

        rightControls.Children.Add(btnMin);
        rightControls.Children.Add(btnClose);
        bar.Children.Add(rightControls);

        return bar;
    }

    private UIElement BuildHeroColumn()
    {
        var grid = new Grid { Margin = new Thickness(34, 58, 28, 26) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top subtle atmospheric emblem (minimal, doesn't obscure the forest)
        var topBadge = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(14),
            Background = Theme.Brush(Color.FromArgb(128, 8, 14, 11)),
            BorderBrush = Theme.Brush(Color.FromArgb(85, 132, 162, 138)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 5, 13, 5)
        };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal };
        topRow.Children.Add(Icons.Fill(Icons.Pine, 13, Theme.MossBright));
        topRow.Children.Add(new TextBlock
        {
            Text = "ОЗВУЧКА · ТЕКСТУРЫ · ВИДЕО  ·  REDLOADER MOD",
            FontFamily = Theme.HeadingFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Fog),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0.5, 0, 0)
        });
        topBadge.Child = topRow;
        Grid.SetRow(topBadge, 0);
        grid.Children.Add(topBadge);

        // Bottom hero branding block
        var heroStack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };

        // Eyebrow label
        var eyebrow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 6) };
        eyebrow.Children.Add(new Border
        {
            Width = 3,
            Height = 13,
            CornerRadius = new CornerRadius(1.5),
            Background = Theme.Brush(Theme.CrimsonBright),
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        eyebrow.Children.Add(new TextBlock
        {
            Text = "COMPLETE RUSSIAN LOCALIZATION",
            FontFamily = Theme.HeadingFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Fog),
            VerticalAlignment = VerticalAlignment.Center
        });
        heroStack.Children.Add(eyebrow);

        // Iconic Sons of the Forest stacked blood-red logo
        var titleBrush = Theme.VerticalGradient(Color.FromRgb(236, 52, 44), Color.FromRgb(176, 22, 18));
        var titleShadow = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 4, Direction = 300, Opacity = 0.90 };

        var logoBox = new StackPanel { Effect = titleShadow, Margin = new Thickness(0, -4, 0, 2) };
        var topTitleRow = new StackPanel { Orientation = Orientation.Horizontal };
        topTitleRow.Children.Add(new TextBlock
        {
            Text = "SONS",
            FontFamily = Theme.DisplayFont,
            FontSize = 62,
            Foreground = titleBrush,
            LineHeight = 58,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        });
        var ofTheStack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 7) };
        ofTheStack.Children.Add(new TextBlock
        {
            Text = "OF",
            FontFamily = Theme.DisplayFont,
            FontSize = 20,
            Foreground = titleBrush,
            LineHeight = 20,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        });
        ofTheStack.Children.Add(new TextBlock
        {
            Text = "THE",
            FontFamily = Theme.DisplayFont,
            FontSize = 20,
            Foreground = titleBrush,
            LineHeight = 20,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        });
        topTitleRow.Children.Add(ofTheStack);
        logoBox.Children.Add(topTitleRow);

        logoBox.Children.Add(new TextBlock
        {
            Text = "FOREST",
            FontFamily = Theme.DisplayFont,
            FontSize = 62,
            Foreground = titleBrush,
            LineHeight = 58,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Margin = new Thickness(0, -4, 0, 0)
        });
        heroStack.Children.Add(logoBox);

        // Russian Subtitle
        heroStack.Children.Add(new TextBlock
        {
            Text = "Р У С С К А Я   Л О К А Л И З А Ц И Я",
            FontFamily = Theme.HeadingFont,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            Margin = new Thickness(2, 6, 0, 10),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 2, Opacity = 0.85 }
        });

        // Tapering crimson-moss divider
        heroStack.Children.Add(new Rectangle
        {
            Width = 260,
            Height = 2,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2, 0, 0, 14),
            Fill = Theme.HorizontalGradient(
                (0.0, Theme.CrimsonBright),
                (0.55, Color.FromArgb(160, 180, 34, 28)),
                (1.0, Color.FromArgb(0, 180, 34, 28)))
        });

        // Metadata chips (Version, Author TEO, RedLoader)
        var pkg = Installer.ReadPackageInfo(_packageDir);
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        chips.Children.Add(CreateMetaChip($"Версия {pkg?.Version ?? AppVersion}", Theme.MossBright, withDot: true));
        chips.Children.Add(CreateMetaChip($"Автор: {Author}", Theme.Bone, withDot: false));
        chips.Children.Add(CreateMetaChip($"RedLoader {pkg?.RedLoaderVersion ?? "0.8.6"}", Theme.Fog, withDot: false));
        heroStack.Children.Add(chips);

        // Safety note
        heroStack.Children.Add(new TextBlock
        {
            Text = "Файлы игры и сохранения не изменяются.\nБезопасная установка по SHA-256 · Мгновенное отключение в любой момент.",
            FontFamily = Theme.BodyFont,
            FontSize = 11.5,
            LineHeight = 17,
            Foreground = Theme.Brush(Color.FromArgb(205, 186, 196, 184)),
            Margin = new Thickness(2, 0, 0, 16)
        });

        // Community links row (GitHub + Discord)
        var linksRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var btnGitHub = new ForestButton(ForestButton.Kind.GhostGlass, "GitHub  ·  Teo1515/SonsOfTheForest-RU", Icons.GitHub, true, 36, 11.5)
        {
            Margin = new Thickness(0, 0, 9, 0),
            ToolTip = RepoUrl
        };
        btnGitHub.SetIcon(Icons.GitHub, true, 15);
        btnGitHub.Click += (_, _) => OpenUrl(RepoUrl);
        linksRow.Children.Add(btnGitHub);

        var btnDiscord = new ForestButton(ForestButton.Kind.GhostGlass, "Discord", Icons.Discord, true, 36, 11.5)
        {
            ToolTip = DiscordUrl
        };
        btnDiscord.SetIcon(Icons.Discord, true, 16);
        btnDiscord.Click += (_, _) => OpenUrl(DiscordUrl);
        linksRow.Children.Add(btnDiscord);

        heroStack.Children.Add(linksRow);

        Grid.SetRow(heroStack, 1);
        grid.Children.Add(heroStack);
        return grid;
    }

    private static Border CreateMetaChip(string text, Color accent, bool withDot)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (withDot)
        {
            row.Children.Add(new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = Theme.Brush(accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            });
        }
        row.Children.Add(new TextBlock
        {
            Text = text,
            FontFamily = Theme.HeadingFont,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = Theme.Brush(accent),
            VerticalAlignment = VerticalAlignment.Center
        });
        return new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = Theme.Brush(Color.FromArgb(165, 9, 15, 12)),
            BorderBrush = Theme.Brush(Color.FromArgb(110, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 4, 11, 4),
            Margin = new Thickness(0, 0, 8, 6),
            Child = row
        };
    }

    private UIElement BuildRightConsoleShell()
    {
        var panel = new Grid
        {
            Background = Theme.Brush(Color.FromArgb(156, 8, 13, 10))
        };

        // Soft glowing vertical divider line on the left edge of the console
        panel.Children.Add(new Rectangle
        {
            Width = 1,
            HorizontalAlignment = HorizontalAlignment.Left,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, 120, 150, 126), 0.0),
                new(Color.FromArgb(90, 120, 150, 126), 0.22),
                new(Color.FromArgb(75, 120, 150, 126), 0.78),
                new(Color.FromArgb(0, 120, 150, 126), 1.0)
            }, new Point(0.5, 0), new Point(0.5, 1))
        });

        _viewHost = new Grid { Margin = new Thickness(28, 56, 28, 22) };
        panel.Children.Add(_viewHost);

        // Floating subtle toast notification at bottom of console (for quick feedback)
        _toastText = new TextBlock
        {
            FontFamily = Theme.BodyFont,
            FontSize = 11.5,
            Foreground = Theme.Brush(Theme.Bone),
            TextWrapping = TextWrapping.Wrap
        };
        _toastBanner = new Border
        {
            Visibility = Visibility.Collapsed,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(28, 0, 28, 16),
            CornerRadius = new CornerRadius(8),
            Background = Theme.Brush(Color.FromArgb(235, 18, 30, 22)),
            BorderBrush = Theme.Brush(Theme.BorderMoss),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 8),
            Child = _toastText
        };
        panel.Children.Add(_toastBanner);

        return panel;
    }

    // =========================================================================
    // VIEW 1: MAIN SCREEN (ГЛАВНОЕ ОКНО)
    // =========================================================================
    private void ShowMainView(bool animate = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Game Folder Card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Diagnostics Card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Modular Components Card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Dual Language Toggles Card
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Actions + Log

        // Header row
        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock
        {
            Text = "ЦЕНТР УСТАНОВКИ",
            FontFamily = Theme.HeadingFont,
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            VerticalAlignment = VerticalAlignment.Center
        });

        _mainStatusDot = new Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(Theme.MossBright), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        _mainStatusPillText = new TextBlock { FontFamily = Theme.HeadingFont, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.MossBright), VerticalAlignment = VerticalAlignment.Center };
        var pillStack = new StackPanel { Orientation = Orientation.Horizontal };
        pillStack.Children.Add(_mainStatusDot);
        pillStack.Children.Add(_mainStatusPillText);
        _mainStatusPill = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(11),
            Background = Theme.Brush(Color.FromArgb(140, 16, 30, 20)),
            BorderBrush = Theme.Brush(Theme.BorderMoss),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 3.5, 10, 3.5),
            Child = pillStack
        };
        header.Children.Add(_mainStatusPill);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // Game Folder Card (compact)
        var folderCard = CreateGlassCard(new Thickness(13, 9, 13, 9));
        folderCard.Margin = new Thickness(0, 0, 0, 9);
        var fcGrid = new Grid();
        fcGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        fcGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var fcTop = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        var fcLabelStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        fcLabelStack.Children.Add(Icons.Stroke(Icons.Folder, 12.5, Theme.Ash, 1.8));
        fcLabelStack.Children.Add(new TextBlock
        {
            Text = "ПАПКА ИГРЫ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(6, 0.5, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        _mainPathSourceText = new TextBlock
        {
            Text = _autoDetected ? "Steam" : "Вручную",
            FontFamily = Theme.MonoFont,
            FontSize = 9.5,
            Foreground = Theme.Brush(Theme.MossBright)
        };
        _mainPathSourceBadge = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = Theme.Brush(Color.FromArgb(115, 22, 44, 26)),
            BorderBrush = Theme.Brush(Color.FromArgb(95, 110, 170, 96)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 1, 6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _mainPathSourceText
        };
        fcLabelStack.Children.Add(_mainPathSourceBadge);
        fcTop.Children.Add(fcLabelStack);

        var btnChangeDir = new ForestButton(ForestButton.Kind.GhostGlass, "Изменить", null, false, 24, 10.5)
        {
            HorizontalAlignment = HorizontalAlignment.Right
        };
        btnChangeDir.Click += (_, _) => ShowFolderSelectView();
        fcTop.Children.Add(btnChangeDir);
        Grid.SetRow(fcTop, 0);
        fcGrid.Children.Add(fcTop);

        _mainPathText = new TextBlock
        {
            FontFamily = Theme.MonoFont,
            FontSize = 10.8,
            Foreground = Theme.Brush(Theme.Bone),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetRow(_mainPathText, 1);
        fcGrid.Children.Add(_mainPathText);
        folderCard.Child = fcGrid;
        Grid.SetRow(folderCard, 1);
        root.Children.Add(folderCard);

        // System Diagnostics / Readiness Card (compact)
        var diagCard = CreateGlassCard(new Thickness(13, 9, 13, 9));
        diagCard.Margin = new Thickness(0, 0, 0, 9);
        var diagOuter = new StackPanel();
        _diagList = new StackPanel();
        diagOuter.Children.Add(_diagList);

        _mainAlertText = new TextBlock
        {
            FontFamily = Theme.BodyFont,
            FontSize = 11,
            Foreground = Theme.Brush(Color.FromRgb(250, 214, 152)),
            TextWrapping = TextWrapping.Wrap
        };
        _mainAlertBox = new Border
        {
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 7, 0, 0),
            CornerRadius = new CornerRadius(6),
            Background = Theme.Brush(Color.FromArgb(135, 52, 34, 12)),
            BorderBrush = Theme.Brush(Color.FromArgb(145, 226, 166, 60)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 6, 9, 6),
            Child = _mainAlertText
        };
        diagOuter.Children.Add(_mainAlertBox);
        diagCard.Child = diagOuter;
        Grid.SetRow(diagCard, 2);
        root.Children.Add(diagCard);

        // Modular Components Card (3 independent checkboxes)
        var compCard = CreateGlassCard(new Thickness(13, 9, 13, 9));
        compCard.Margin = new Thickness(0, 0, 0, 9);
        var compOuter = new StackPanel();
        var compHead = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        var compTitleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        compTitleStack.Children.Add(Icons.Stroke(Icons.Layers, 12.5, Theme.Ash, 1.8));
        compTitleStack.Children.Add(new TextBlock
        {
            Text = "КОМПОНЕНТЫ ЛОКАЛИЗАЦИИ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(6, 0.5, 0, 0)
        });
        compHead.Children.Add(compTitleStack);
        compHead.Children.Add(new TextBlock
        {
            Text = "Независимые обновления",
            FontFamily = Theme.BodyFont,
            FontSize = 9.8,
            Foreground = Theme.Brush(Theme.Muted),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        compOuter.Children.Add(compHead);

        _componentsList = new StackPanel();
        compOuter.Children.Add(_componentsList);
        compCard.Child = compOuter;
        Grid.SetRow(compCard, 3);
        root.Children.Add(compCard);

        // Dual Independent Language Toggles Card (synced with in-game settings)
        var toggleCard = CreateGlassCard(new Thickness(13, 9, 13, 9));
        toggleCard.Margin = new Thickness(0, 0, 0, 10);
        var tOuter = new StackPanel();
        var tCols = new Grid();
        tCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        tCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        UIElement BuildCompactToggle(string title, string iconData, out ForestToggle toggle, out TextBlock stateLabel, Action onChanged)
        {
            var g = new Grid();
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Icons.Stroke(iconData, 14, Theme.MossBright, 1.8));
            left.Children.Add(new TextBlock
            {
                Text = title,
                FontFamily = Theme.BodyFont,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Brush(Theme.Bone),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            g.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            stateLabel = new TextBlock
            {
                Text = "ВКЛ",
                FontFamily = Theme.HeadingFont,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Brush(Theme.MossBright),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            toggle = new ForestToggle { Width = 42, Height = 22 };
            toggle.CheckedChanged += (_, _) => onChanged();
            right.Children.Add(stateLabel);
            right.Children.Add(toggle);
            g.Children.Add(right);
            return g;
        }

        var voiceCell = BuildCompactToggle("Озвучка", Icons.Volume, out _voiceToggle, out _voiceStateLabel, ToggleVoiceOver);
        Grid.SetColumn(voiceCell, 0);
        tCols.Children.Add(voiceCell);

        var sep = new Rectangle { Width = 1, Height = 20, Fill = Theme.Brush(Theme.BorderSubtle), HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(sep, 1);
        tCols.Children.Add(sep);

        var visualCell = BuildCompactToggle("Надписи", Icons.Image, out _visualToggle, out _visualStateLabel, ToggleVisual);
        Grid.SetColumn(visualCell, 2);
        tCols.Children.Add(visualCell);

        tOuter.Children.Add(tCols);
        tOuter.Children.Add(new TextBlock
        {
            Text = "Язык озвучки и язык надписей также переключаются независимо в настройках игры",
            FontFamily = Theme.BodyFont,
            FontSize = 9.8,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 5, 0, 0)
        });
        toggleCard.Child = tOuter;
        Grid.SetRow(toggleCard, 4);
        root.Children.Add(toggleCard);

        // Action buttons stack at bottom
        var actions = new StackPanel();
        _btnInstall = new ForestButton(ForestButton.Kind.PrimaryCrimson, "УСТАНОВИТЬ ЛОКАЛИЗАЦИЮ", Icons.Download, false, 44, 13)
        {
            Margin = new Thickness(0, 0, 0, 8)
        };
        _btnInstall.SetIcon(Icons.Download, false, 15);
        _btnInstall.Click += async (_, _) => await StartInstallAsync();
        actions.Children.Add(_btnInstall);

        var secRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        secRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        secRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
        secRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _btnVerify = new ForestButton(ForestButton.Kind.GhostGlass, "Проверить SHA-256", Icons.Shield, false, 36, 11.2);
        _btnVerify.SetIcon(Icons.Shield, false, 14);
        _btnVerify.Click += async (_, _) => await StartVerifyAsync();
        Grid.SetColumn(_btnVerify, 0);
        secRow.Children.Add(_btnVerify);

        _btnUninstall = new ForestButton(ForestButton.Kind.DangerOutline, "Удалить...", Icons.Trash, false, 36, 11.2);
        _btnUninstall.SetIcon(Icons.Trash, false, 14);
        _btnUninstall.Click += (_, _) => ShowUninstallView();
        Grid.SetColumn(_btnUninstall, 2);
        secRow.Children.Add(_btnUninstall);

        actions.Children.Add(secRow);

        _mainLogText = new TextBlock
        {
            FontFamily = Theme.BodyFont,
            FontSize = 10.8,
            Foreground = Theme.Brush(Theme.Ash),
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 15
        };
        actions.Children.Add(_mainLogText);

        Grid.SetRow(actions, 6);
        root.Children.Add(actions);

        SwapView(root, animate);
        RefreshMainState();
    }

    private List<string> GetSelectedAvailableComponents(Installer.PackageInfo pkg)
    {
        var list = new List<string>();
        if (pkg == null) return list;
        foreach (var cid in Installer.AllUserComponents)
        {
            if (pkg.Components.TryGetValue(cid, out var c) &&
                (c.IsAvailableLocally || !string.IsNullOrWhiteSpace(c.DownloadUrl)) &&
                _selectedComponents.TryGetValue(cid, out var sel) && sel)
            {
                list.Add(cid);
            }
        }
        return list;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024L * 1024L) return $"{bytes / 1073741824.0:F2} ГБ";
        if (bytes >= 1024L * 1024L) return $"{bytes / 1048576.0:F1} МБ";
        if (bytes >= 1024L) return $"{bytes / 1024.0:F0} КБ";
        return $"{bytes} Б";
    }

    private void RefreshMainState()
    {
        bool hasGame = Installer.HasGameExe(_gameDir);
        var pkg = Installer.ReadPackageInfo(_packageDir);
        bool hasPkg = pkg != null && Installer.HasValidPackage(_packageDir);
        string reqRl = pkg?.RedLoaderVersion ?? RedLoaderManager.RecommendedVersion;
        var rl = RedLoaderManager.Inspect(_gameDir, reqRl);
        var installed = hasGame ? Installer.ReadAllInstalledRecords(_gameDir) : new Dictionary<string, Installer.InstallRecord>();
        bool anyInstalled = installed.Count > 0;
        bool gameRunning = Installer.IsGameRunning();

        // Populate modular component rows
        _componentsList.Children.Clear();
        bool anyUpdateAvailable = false;
        foreach (var cid in Installer.AllUserComponents)
        {
            Installer.ComponentPackageInfo ci = null;
            bool inPkg = pkg != null && pkg.Components.TryGetValue(cid, out ci) && (ci.IsAvailableLocally || !string.IsNullOrWhiteSpace(ci.DownloadUrl));
            installed.TryGetValue(cid, out var rec);

            bool hasUpdate = inPkg && rec != null && !string.Equals(rec.version, ci.Version, StringComparison.OrdinalIgnoreCase);
            if (hasUpdate) anyUpdateAvailable = true;

            if (!inPkg) _selectedComponents[cid] = false;

            string badgeText;
            Color badgeColor;
            if (hasUpdate)
            {
                badgeText = $"v{rec.version} → v{ci.Version}";
                badgeColor = Theme.IceBlue;
            }
            else if (rec != null)
            {
                badgeText = $"Установлено v{rec.version}";
                badgeColor = Theme.MossBright;
            }
            else if (inPkg)
            {
                badgeText = $"v{ci.Version}";
                badgeColor = Theme.Fog;
            }
            else
            {
                badgeText = "Нет в пакете";
                badgeColor = Theme.Muted;
            }

            string sub = inPkg
                ? (cid == Installer.CompVoice && ci.EventsCount > 0
                    ? $"{ci.EventsCount} сцен · {ci.FilesCount} файлов · {FormatSize(ci.TotalBytes)}"
                    : $"{ci.FilesCount} файлов · {FormatSize(ci.TotalBytes)}")
                : (rec != null ? $"Установлено ({rec.files.Count} файлов) — не затрагивается" : Installer.ComponentDefaultDesc(cid));

            string iconData = cid switch
            {
                Installer.CompVoice => Icons.Volume,
                Installer.CompTextures => Icons.Image,
                _ => Icons.Film
            };

            bool isChecked = inPkg && _selectedComponents.TryGetValue(cid, out var ch) && ch;
            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = Theme.Brush(isChecked ? Color.FromArgb(140, 22, 34, 26) : Color.FromArgb(85, 12, 18, 14)),
                BorderBrush = Theme.Brush(isChecked ? Color.FromArgb(115, 114, 174, 98) : Color.FromArgb(55, 110, 132, 115)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, cid == Installer.CompVideos ? 0 : 5),
                Cursor = inPkg ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
                Opacity = inPkg ? 1.0 : 0.62
            };

            var rowGrid = new Grid();
            var leftStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var chkIcon = Icons.Stroke(Icons.Check, 10.5, Colors.White, 2.4);
            chkIcon.Visibility = isChecked ? Visibility.Visible : Visibility.Collapsed;
            var chkBox = new Border
            {
                Width = 17,
                Height = 17,
                CornerRadius = new CornerRadius(4),
                Background = Theme.Brush(isChecked ? Theme.Crimson : Theme.InputBg),
                BorderBrush = Theme.Brush(isChecked ? Theme.CrimsonBright : Theme.BorderSubtle),
                BorderThickness = new Thickness(1.1),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = chkIcon
            };
            leftStack.Children.Add(chkBox);
            leftStack.Children.Add(Icons.Stroke(iconData, 13.5, isChecked ? Theme.MossBright : Theme.Ash, 1.8));

            var textStack = new StackPanel { Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = ci?.Title ?? Installer.ComponentDisplayTitle(cid),
                FontFamily = Theme.BodyFont,
                FontSize = 11.6,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Brush(inPkg ? Theme.Bone : Theme.Fog)
            });
            textStack.Children.Add(new TextBlock
            {
                Text = sub,
                FontFamily = Theme.MonoFont,
                FontSize = 9.5,
                Foreground = Theme.Brush(Theme.Ash)
            });
            leftStack.Children.Add(textStack);
            rowGrid.Children.Add(leftStack);

            var badge = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(5),
                Background = Theme.Brush(Color.FromArgb(120, 12, 20, 16)),
                BorderBrush = Theme.Brush(Color.FromArgb(100, badgeColor.R, badgeColor.G, badgeColor.B)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 2, 6, 2),
                Child = new TextBlock
                {
                    Text = badgeText,
                    FontFamily = Theme.MonoFont,
                    FontSize = 9.3,
                    Foreground = Theme.Brush(badgeColor)
                }
            };
            rowGrid.Children.Add(badge);
            rowBorder.Child = rowGrid;

            if (inPkg)
            {
                var capturedId = cid;
                rowBorder.MouseLeftButtonUp += (_, _) =>
                {
                    if (_busy) return;
                    _selectedComponents[capturedId] = !(_selectedComponents.TryGetValue(capturedId, out var cur) && cur);
                    RefreshMainState();
                };
            }

            _componentsList.Children.Add(rowBorder);
        }

        var selected = GetSelectedAvailableComponents(pkg);
        var problem = Installer.Check(_gameDir, hasPkg ? _packageDir : null, selected.Count > 0 ? selected : null);
        bool needsAutoRedLoader = hasGame && hasPkg && !gameRunning && rl.CanAutoInstall && selected.Count > 0;

        // Path card
        _mainPathText.Text = string.IsNullOrWhiteSpace(_gameDir) ? "Папка игры не выбрана" : _gameDir;
        _mainPathText.ToolTip = _gameDir;
        _mainPathText.Foreground = Theme.Brush(hasGame ? Theme.Bone : Theme.Amber);
        _mainPathSourceBadge.Visibility = string.IsNullOrWhiteSpace(_gameDir) ? Visibility.Collapsed : Visibility.Visible;
        _mainPathSourceText.Text = _autoDetected ? "Steam" : "Вручную";

        // Status pill
        Color pillColor;
        string pillText;
        if (needsAutoRedLoader)
        {
            pillColor = Theme.Amber;
            pillText = "ТРЕБУЕТСЯ REDLOADER";
        }
        else if (problem != null || !hasPkg)
        {
            pillColor = Theme.Amber;
            pillText = "НУЖНО ВНИМАНИЕ";
        }
        else if (anyUpdateAvailable)
        {
            pillColor = Theme.IceBlue;
            pillText = "ДОСТУПНО ОБНОВЛЕНИЕ";
        }
        else if (!anyInstalled)
        {
            pillColor = Theme.MossBright;
            pillText = "ГОТОВО К УСТАНОВКЕ";
        }
        else
        {
            pillColor = Theme.MossBright;
            pillText = $"УСТАНОВЛЕНО ({installed.Count}/3)";
        }
        _mainStatusDot.Fill = Theme.Brush(pillColor);
        _mainStatusPillText.Text = pillText;
        _mainStatusPillText.Foreground = Theme.Brush(pillColor);
        _mainStatusPill.BorderBrush = Theme.Brush(Color.FromArgb(125, pillColor.R, pillColor.G, pillColor.B));

        // Diagnostics rows (compact 2-row readiness)
        _diagList.Children.Clear();
        _diagList.Children.Add(CreateDiagRow("Игра Sons of the Forest", hasGame ? "Найдена" : "Не найдена", hasGame));
        _diagList.Children.Add(CreateDiagRow("Загрузчик RedLoader", rl.Summary, rl.IsReady, isLast: true));

        // Contextual alert
        if (needsAutoRedLoader)
        {
            _mainAlertBox.Visibility = Visibility.Visible;
            _mainAlertBox.Background = Theme.Brush(Color.FromArgb(145, 58, 32, 12));
            _mainAlertBox.BorderBrush = Theme.Brush(Color.FromArgb(160, 232, 174, 68));
            _mainAlertText.Foreground = Theme.Brush(Color.FromRgb(252, 222, 166));
            _mainAlertText.Text = $"RedLoader не установлен. Нажмите «Установить» — откроется окно установки RedLoader {RedLoaderManager.RecommendedVersion}.";
        }
        else if (rl.Status == RedLoaderManager.Status.Incompatible)
        {
            _mainAlertBox.Visibility = Visibility.Visible;
            _mainAlertBox.Background = Theme.Brush(Color.FromArgb(150, 58, 22, 18));
            _mainAlertBox.BorderBrush = Theme.Brush(Theme.BorderCrimson);
            _mainAlertText.Foreground = Theme.Brush(Color.FromRgb(252, 206, 198));
            _mainAlertText.Text = $"Установлен устаревший RedLoader v{rl.InstalledVersion} (нужна {rl.RequiredVersion}+). Обновите RedLoader вручную.";
        }
        else if (problem != null)
        {
            _mainAlertBox.Visibility = Visibility.Visible;
            _mainAlertBox.Background = Theme.Brush(Color.FromArgb(145, 58, 32, 12));
            _mainAlertBox.BorderBrush = Theme.Brush(Color.FromArgb(160, 232, 174, 68));
            _mainAlertText.Foreground = Theme.Brush(Color.FromRgb(252, 222, 166));
            _mainAlertText.Text = problem;
        }
        else if (!hasPkg)
        {
            _mainAlertBox.Visibility = Visibility.Visible;
            _mainAlertBox.Background = Theme.Brush(Color.FromArgb(145, 58, 32, 12));
            _mainAlertBox.BorderBrush = Theme.Brush(Color.FromArgb(160, 232, 174, 68));
            _mainAlertText.Foreground = Theme.Brush(Color.FromRgb(252, 222, 166));
            _mainAlertText.Text = "Папка package рядом с установщиком не найдена. Распакуйте архив полностью.";
        }
        else if (selected.Count == 0)
        {
            _mainAlertBox.Visibility = Visibility.Visible;
            _mainAlertBox.Background = Theme.Brush(Color.FromArgb(145, 58, 32, 12));
            _mainAlertBox.BorderBrush = Theme.Brush(Color.FromArgb(160, 232, 174, 68));
            _mainAlertText.Foreground = Theme.Brush(Color.FromRgb(252, 222, 166));
            _mainAlertText.Text = "Отметьте хотя бы один компонент выше для установки или обновления.";
        }
        else
        {
            _mainAlertBox.Visibility = Visibility.Collapsed;
        }

        // Dual independent toggles state
        bool canToggle = hasGame && Directory.Exists(_gameDir);
        _voiceToggle.IsEnabled = canToggle;
        bool voiceOn = canToggle && Installer.IsVoiceEnabled(_gameDir);
        _voiceToggle.SetCheckedSilent(voiceOn);
        _voiceStateLabel.Text = voiceOn ? "ВКЛ" : "ВЫКЛ";
        _voiceStateLabel.Foreground = Theme.Brush(voiceOn ? Theme.MossBright : Theme.Ash);

        _visualToggle.IsEnabled = canToggle;
        bool visualOn = canToggle && Installer.IsVisualEnabled(_gameDir);
        _visualToggle.SetCheckedSilent(visualOn);
        _visualStateLabel.Text = visualOn ? "ВКЛ" : "ВЫКЛ";
        _visualStateLabel.Foreground = Theme.Brush(visualOn ? Theme.MossBright : Theme.Ash);

        // Primary action button label
        bool selectedHasUpdate = selected.Any(cid =>
            installed.TryGetValue(cid, out var r) &&
            pkg.Components.TryGetValue(cid, out var c) &&
            !string.Equals(r.version, c.Version, StringComparison.OrdinalIgnoreCase));
        bool allSelectedAlreadyInstalled = selected.Count > 0 && selected.All(cid => installed.ContainsKey(cid));

        if (selectedHasUpdate)
        {
            _btnInstall.Text = $"ОБНОВИТЬ ВЫБРАННОЕ ({selected.Count})";
            _btnInstall.SetIcon(Icons.Refresh, false, 15);
        }
        else if (allSelectedAlreadyInstalled)
        {
            _btnInstall.Text = $"ПЕРЕУСТАНОВИТЬ ВЫБРАННОЕ ({selected.Count})";
            _btnInstall.SetIcon(Icons.Refresh, false, 15);
        }
        else
        {
            _btnInstall.Text = selected.Count == 3 ? "УСТАНОВИТЬ ПОЛНУЮ ЛОКАЛИЗАЦИЮ" : $"УСТАНОВИТЬ ВЫБРАННОЕ ({selected.Count})";
            _btnInstall.SetIcon(Icons.Download, false, 15);
        }

        _btnInstall.IsEnabled = !_busy && selected.Count > 0 && ((problem == null && hasPkg) || needsAutoRedLoader);
        _btnVerify.IsEnabled = !_busy && anyInstalled;
        _btnUninstall.IsEnabled = !_busy && anyInstalled;

        if (!string.IsNullOrEmpty(_lastFeedback))
        {
            _mainLogText.Text = _lastFeedback;
            _mainLogText.Foreground = Theme.Brush(_lastFeedbackError ? Color.FromRgb(245, 148, 138) : Theme.MossBright);
        }
        else
        {
            _mainLogText.Text = anyInstalled
                ? $"Установлено файлов: {Installer.TotalInstalledFileCount(_gameDir)} · Проверка SHA-256 доступна."
                : needsAutoRedLoader
                    ? "Будет предложена автоматическая установка RedLoader 0.8.6."
                    : "Выберите нужные компоненты и нажмите «Установить».";
            _mainLogText.Foreground = Theme.Brush(Theme.Ash);
        }
    }

    private void ToggleVoiceOver()
    {
        if (!Directory.Exists(_gameDir)) return;
        try
        {
            Installer.SetVoiceEnabled(_gameDir, _voiceToggle.IsChecked);
            _voiceStateLabel.Text = _voiceToggle.IsChecked ? "ВКЛ" : "ВЫКЛ";
            _voiceStateLabel.Foreground = Theme.Brush(_voiceToggle.IsChecked ? Theme.MossBright : Theme.Ash);
            _lastFeedbackError = false;
            _lastFeedback = _voiceToggle.IsChecked
                ? "Русская озвучка включена (UserData\\SonsOfTheForestRU.cfg)"
                : "Русская озвучка выключена (оригинальные голоса)";
            _mainLogText.Text = _lastFeedback;
            _mainLogText.Foreground = Theme.Brush(Theme.MossBright);
        }
        catch (Exception ex)
        {
            _lastFeedbackError = true;
            _lastFeedback = "Ошибка записи конфига: " + ex.Message;
            _mainLogText.Text = _lastFeedback;
            _mainLogText.Foreground = Theme.Brush(Color.FromRgb(245, 148, 138));
        }
    }

    private void ToggleVisual()
    {
        if (!Directory.Exists(_gameDir)) return;
        try
        {
            Installer.SetVisualEnabled(_gameDir, _visualToggle.IsChecked);
            _visualStateLabel.Text = _visualToggle.IsChecked ? "ВКЛ" : "ВЫКЛ";
            _visualStateLabel.Foreground = Theme.Brush(_visualToggle.IsChecked ? Theme.MossBright : Theme.Ash);
            _lastFeedbackError = false;
            _lastFeedback = _visualToggle.IsChecked
                ? "Русские надписи и видео включены (SonsOfTheForestRU_TexturesPoC.cfg)"
                : "Русские надписи и видео выключены (оригинальные текстуры и ролики)";
            _mainLogText.Text = _lastFeedback;
            _mainLogText.Foreground = Theme.Brush(Theme.MossBright);
        }
        catch (Exception ex)
        {
            _lastFeedbackError = true;
            _lastFeedback = "Ошибка записи конфига: " + ex.Message;
            _mainLogText.Text = _lastFeedback;
            _mainLogText.Foreground = Theme.Brush(Color.FromRgb(245, 148, 138));
        }
    }

    // =========================================================================
    // VIEW 2: FOLDER SELECTION SCREEN (ВЫБОР ПАПКИ ИГРЫ)
    // =========================================================================
    private void ShowFolderSelectView(bool animate = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Input
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Steam Discovery
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Live Check
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Buttons

        // Header with Back button
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var btnBack = new ForestButton(ForestButton.Kind.GhostGlass, "", Icons.ArrowLeft, false, 30) { Width = 34, Margin = new Thickness(0, 0, 11, 0) };
        btnBack.SetIcon(Icons.ArrowLeft, false, 14);
        btnBack.Click += (_, _) => ShowMainView();
        header.Children.Add(btnBack);
        header.Children.Add(new TextBlock
        {
            Text = "ВЫБОР ПАПКИ ИГРЫ",
            FontFamily = Theme.HeadingFont,
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // Input Card
        var inputCard = CreateGlassCard(new Thickness(14, 12, 14, 12));
        inputCard.Margin = new Thickness(0, 0, 0, 11);
        var icStack = new StackPanel();
        icStack.Children.Add(new TextBlock
        {
            Text = "ПУТЬ К ПАПКЕ SONS OF THE FOREST",
            FontFamily = Theme.HeadingFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 0, 0, 7)
        });

        var inputRow = new Grid();
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pathBox = new TextBox
        {
            Text = _gameDir ?? "",
            FontFamily = Theme.MonoFont,
            FontSize = 11.5,
            Foreground = Theme.Brush(Theme.Bone),
            CaretBrush = Theme.Brush(Theme.CrimsonBright),
            SelectionBrush = Theme.Brush(Color.FromArgb(140, 212, 36, 30)),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 0, 8, 0)
        };
        var pathBoxBorder = new Border
        {
            Height = 36,
            CornerRadius = new CornerRadius(7),
            Background = Theme.Brush(Theme.InputBg),
            BorderBrush = Theme.Brush(Theme.BorderSubtle),
            BorderThickness = new Thickness(1),
            Child = pathBox
        };
        pathBox.GotFocus += (_, _) => pathBoxBorder.BorderBrush = Theme.Brush(Theme.BorderCrimson);
        pathBox.LostFocus += (_, _) => pathBoxBorder.BorderBrush = Theme.Brush(Theme.BorderSubtle);
        Grid.SetColumn(pathBoxBorder, 0);
        inputRow.Children.Add(pathBoxBorder);

        var btnBrowse = new ForestButton(ForestButton.Kind.GhostGlass, "Обзор...", Icons.Folder, false, 36, 11.5);
        btnBrowse.SetIcon(Icons.Folder, false, 14);
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Выберите папку с установленной игрой Sons Of The Forest",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(pathBox.Text) ? pathBox.Text : ""
            };
            var owner = new Win32Owner(new WindowInteropHelper(this).Handle);
            if (dlg.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK)
                pathBox.Text = dlg.SelectedPath;
        };
        Grid.SetColumn(btnBrowse, 2);
        inputRow.Children.Add(btnBrowse);

        icStack.Children.Add(inputRow);
        inputCard.Child = icStack;
        Grid.SetRow(inputCard, 1);
        root.Children.Add(inputCard);

        // Steam Auto-Detection Card
        var steamCard = CreateGlassCard(new Thickness(14, 11, 14, 11));
        steamCard.Margin = new Thickness(0, 0, 0, 11);
        var steamStack = new StackPanel();
        var steamTop = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        steamTop.Children.Add(new TextBlock
        {
            Text = "АВТОПОИСК В БИБЛИОТЕКАХ STEAM",
            FontFamily = Theme.HeadingFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            VerticalAlignment = VerticalAlignment.Center
        });
        var btnScan = new ForestButton(ForestButton.Kind.GhostGlass, "Найти", Icons.Search, false, 26, 11)
        {
            HorizontalAlignment = HorizontalAlignment.Right
        };
        btnScan.SetIcon(Icons.Search, false, 12);
        steamTop.Children.Add(btnScan);
        steamStack.Children.Add(steamTop);

        var candidatesHost = new StackPanel();
        steamStack.Children.Add(candidatesHost);
        steamCard.Child = steamStack;
        Grid.SetRow(steamCard, 2);
        root.Children.Add(steamCard);

        // Live validation card
        var checkCard = CreateGlassCard(new Thickness(14, 11, 14, 11));
        var checkStack = new StackPanel();
        checkCard.Child = checkStack;
        Grid.SetRow(checkCard, 3);
        root.Children.Add(checkCard);

        void PopulateCandidates()
        {
            candidatesHost.Children.Clear();
            var list = Installer.FindAllGameCandidates();
            if (list.Count == 0)
            {
                candidatesHost.Children.Add(new TextBlock
                {
                    Text = "Библиотеки Steam с Sons Of The Forest не найдены. Укажите папку вручную через «Обзор...».",
                    FontFamily = Theme.BodyFont,
                    FontSize = 11.2,
                    Foreground = Theme.Brush(Theme.Ash),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            foreach (var c in list.Take(2))
            {
                var item = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = Theme.Brush(Color.FromArgb(145, 18, 30, 22)),
                    BorderBrush = Theme.Brush(Color.FromArgb(100, 114, 174, 98)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 5),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                var row = new Grid();
                row.Children.Add(new TextBlock
                {
                    Text = c,
                    FontFamily = Theme.MonoFont,
                    FontSize = 10.8,
                    Foreground = Theme.Brush(Theme.Bone),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 62, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                row.Children.Add(new TextBlock
                {
                    Text = "Выбрать",
                    FontFamily = Theme.HeadingFont,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Brush(Theme.MossBright),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                });
                item.Child = row;
                var captured = c;
                item.MouseLeftButtonUp += (_, _) =>
                {
                    pathBox.Text = captured;
                    _autoDetected = true;
                };
                candidatesHost.Children.Add(item);
            }
        }

        void UpdateValidation()
        {
            var p = pathBox.Text?.Trim() ?? "";
            bool exe = Installer.HasGameExe(p);
            var reqRl = Installer.ReadPackageInfo(_packageDir)?.RedLoaderVersion ?? RedLoaderManager.RecommendedVersion;
            var rl = RedLoaderManager.Inspect(p, reqRl);
            var rec = exe ? Installer.ReadRecord(p) : null;

            checkStack.Children.Clear();
            checkStack.Children.Add(new TextBlock
            {
                Text = "ПРОВЕРКА ВЫБРАННОЙ ПАПКИ",
                FontFamily = Theme.HeadingFont,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Brush(Theme.Ash),
                Margin = new Thickness(0, 0, 0, 7)
            });
            checkStack.Children.Add(CreateDiagRow("SonsOfTheForest.exe", exe ? "Обнаружен" : "Не найден", exe));
            checkStack.Children.Add(CreateDiagRow("Загрузчик RedLoader", rl.Summary, rl.IsReady));
            checkStack.Children.Add(CreateDiagRow("Текущая озвучка", rec != null ? $"Версия {rec.version} ({rec.files.Count} файлов)" : "Не установлена", rec != null, neutralWhenFalse: true, isLast: true));
        }

        btnScan.Click += (_, _) =>
        {
            PopulateCandidates();
            var first = Installer.FindGame();
            if (!string.IsNullOrEmpty(first))
            {
                pathBox.Text = first;
                _autoDetected = true;
            }
            UpdateValidation();
        };
        pathBox.TextChanged += (_, _) => UpdateValidation();

        PopulateCandidates();
        UpdateValidation();

        // Bottom confirm / cancel buttons
        var btnRow = new Grid();
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });

        var btnConfirm = new ForestButton(ForestButton.Kind.PrimaryCrimson, "ПРИМЕНИТЬ ПАПКУ", Icons.Check, false, 44, 12.5);
        btnConfirm.SetIcon(Icons.Check, false, 15);
        btnConfirm.Click += (_, _) =>
        {
            var chosen = pathBox.Text?.Trim() ?? "";
            if (!string.Equals(chosen, _gameDir, StringComparison.OrdinalIgnoreCase))
            {
                _gameDir = chosen;
                _autoDetected = Installer.FindAllGameCandidates().Any(c => string.Equals(c, chosen, StringComparison.OrdinalIgnoreCase));
                _lastFeedback = "";
            }
            ShowMainView();
        };
        Grid.SetColumn(btnConfirm, 0);
        btnRow.Children.Add(btnConfirm);

        var btnCancel = new ForestButton(ForestButton.Kind.GhostGlass, "Отмена", null, false, 44, 12);
        btnCancel.Click += (_, _) => ShowMainView();
        Grid.SetColumn(btnCancel, 2);
        btnRow.Children.Add(btnCancel);

        Grid.SetRow(btnRow, 5);
        root.Children.Add(btnRow);

        SwapView(root, animate);
    }

    // =========================================================================
    // VIEW 3: INSTALLING / VERIFYING PROGRESS SCREEN (ПРОЦЕСС УСТАНОВКИ)
    // =========================================================================
    private void BuildProgressView(string title, string[] stepTitles, bool animate = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Percent + Progress Bar
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Pipeline Steps
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Current File Console
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer warning

        // Header
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        header.Children.Add(new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = Theme.Brush(Theme.CrimsonBright),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Effect = new DropShadowEffect { Color = Theme.CrimsonBright, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.9 }
        });
        _progTitle = new TextBlock
        {
            Text = title,
            FontFamily = Theme.HeadingFont,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            VerticalAlignment = VerticalAlignment.Center
        };
        header.Children.Add(_progTitle);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // Big percentage + stage + glowing progress bar card
        var barCard = CreateGlassCard(new Thickness(16, 16, 16, 18));
        barCard.Margin = new Thickness(0, 0, 0, 12);
        var bcStack = new StackPanel();

        var topLine = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        _progStage = new TextBlock
        {
            Text = "Подготовка...",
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
            FontSize = 28,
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

        // 3-step pipeline tracker
        var stepsCard = CreateGlassCard(new Thickness(16, 13, 16, 13));
        stepsCard.Margin = new Thickness(0, 0, 0, 12);
        var stepsStack = new StackPanel();
        stepsStack.Children.Add(new TextBlock
        {
            Text = "ЭТАПЫ ОПЕРАЦИИ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 0, 0, 10)
        });

        _progSteps.Clear();
        bool compact = stepTitles.Length > 4;
        for (int i = 0; i < stepTitles.Length; i++)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, i == stepTitles.Length - 1 ? 0 : (compact ? 5 : 9))
            };
            var iconHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
            double dotSz = compact ? 16 : 20;
            var dot = new Border
            {
                Width = dotSz,
                Height = dotSz,
                CornerRadius = new CornerRadius(dotSz / 2.0),
                Background = Theme.Brush(Color.FromArgb(140, 22, 30, 25)),
                BorderBrush = Theme.Brush(Theme.BorderSubtle),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 9, 0),
                Child = iconHost
            };
            var txt = new TextBlock
            {
                Text = stepTitles[i],
                FontFamily = Theme.BodyFont,
                FontSize = compact ? 11.2 : 12,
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

        // Live file feed card
        var feedCard = CreateGlassCard(new Thickness(14, 11, 14, 11));
        var feedStack = new StackPanel();
        var feedTop = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        feedTop.Children.Add(new TextBlock
        {
            Text = "ТЕКУЩИЙ ФАЙЛ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash)
        });
        _progCounter = new TextBlock
        {
            Text = "0 / 0",
            FontFamily = Theme.MonoFont,
            FontSize = 10.5,
            Foreground = Theme.Brush(Theme.MossBright),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        feedTop.Children.Add(_progCounter);
        feedStack.Children.Add(feedTop);

        _progCurrentFile = new TextBlock
        {
            Text = "Инициализация...",
            FontFamily = Theme.MonoFont,
            FontSize = 11,
            Foreground = Theme.Brush(Theme.Bone),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        feedStack.Children.Add(_progCurrentFile);
        feedCard.Child = feedStack;
        Grid.SetRow(feedCard, 3);
        root.Children.Add(feedCard);

        // Bottom note + optional Cancel button
        var footer = new StackPanel();
        _btnCancelOp = new ForestButton(ForestButton.Kind.DangerOutline, "Отменить операцию", Icons.Close, false, 36, 11.5)
        {
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = _opCts != null ? Visibility.Visible : Visibility.Collapsed
        };
        _btnCancelOp.SetIcon(Icons.Close, false, 13);
        _btnCancelOp.Click += (_, _) =>
        {
            _btnCancelOp.IsEnabled = false;
            _btnCancelOp.Text = "Отмена и откат изменений...";
            _opCts?.Cancel();
        };
        footer.Children.Add(_btnCancelOp);

        footer.Children.Add(new TextBlock
        {
            Text = "Оригинальные файлы игры не затрагиваются. При отмене выполняется безопасный откат.",
            FontFamily = Theme.BodyFont,
            FontSize = 10.8,
            Foreground = Theme.Brush(Theme.Ash),
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetRow(footer, 5);
        root.Children.Add(footer);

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

    private void ApplyProgress(Installer.ProgressInfo info, bool immediate = false)
    {
        _progStage.Text = info.StageTitle;
        _progPercent.Text = $"{Math.Clamp((int)Math.Round(info.Percent), 0, 100)}%";
        if (immediate) _progBar.SetValueImmediate(info.Percent);
        else _progBar.Value = info.Percent;
        _progCounter.Text = $"{info.Current} / {info.Total} файлов";
        _progCurrentFile.Text = info.CurrentFile;
        UpdateProgressSteps(info.StageIndex);
    }

    private void ShowInstallingPreview()
    {
        var pkg = Installer.ReadPackageInfo(_packageDir);
        int total = Math.Max(pkg?.FilesCount ?? 255, 1);
        int cur = Math.Max((int)(total * 0.68), 1);
        BuildProgressView(
            "УСТАНОВКА ЛОКАЛИЗАЦИИ",
            new[]
            {
                "Проверка окружения и контрольных сумм SHA-256",
                "Копирование выбранных компонентов в Mods\\",
                "Запись манифестов installed_*.json"
            },
            animate: false);
        ApplyProgress(new Installer.ProgressInfo(
            1,
            "Установка: Игровые надписи и текстуры",
            cur,
            total,
            @"Mods\SonsOfTheForestRU.TexturesPoC\textures\KeyCardBBaseColor.dds",
            68), immediate: true);
    }

    // =========================================================================
    // VIEW 4: SUCCESS SCREEN (УСПЕШНОЕ ЗАВЕРШЕНИЕ)
    // =========================================================================
    private void ShowSuccessView(int filesCount, string version, bool wasUpdate, bool animate = true)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        // Glowing moss emblem
        var emblem = new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(36),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = Theme.VerticalGradient(Color.FromArgb(200, 48, 96, 44), Color.FromArgb(200, 24, 52, 24)),
            BorderBrush = Theme.Brush(Theme.MossBright),
            BorderThickness = new Thickness(1.5),
            Margin = new Thickness(0, 0, 0, 18),
            Effect = new DropShadowEffect { Color = Theme.MossBright, BlurRadius = 24, ShadowDepth = 0, Opacity = 0.55 },
            Child = Icons.Stroke(Icons.Check, 32, Color.FromRgb(238, 250, 232), 2.8)
        };
        center.Children.Add(emblem);

        center.Children.Add(new TextBlock
        {
            Text = wasUpdate ? "ОБНОВЛЕНИЕ ЗАВЕРШЕНО" : "УСТАНОВКА ЗАВЕРШЕНА",
            FontFamily = Theme.HeadingFont,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 6)
        });

        center.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_lastInstalledSummaryText)
                ? $"Русская локализация v{version} успешно установлена.\nВсе контрольные суммы SHA-256 записаны в манифесты."
                : $"{_lastInstalledSummaryText}\nВсе контрольные суммы SHA-256 записаны в манифесты.",
            FontFamily = Theme.BodyFont,
            FontSize = 12,
            LineHeight = 18,
            Foreground = Theme.Brush(Theme.Fog),
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 18)
        });

        // 3-column metrics strip
        var statsCard = CreateGlassCard(new Thickness(10, 12, 10, 12));
        statsCard.Margin = new Thickness(0, 0, 0, 14);
        var statsGrid = new Grid();
        statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        UIElement StatCell(string label, string val, Color valColor)
        {
            var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            s.Children.Add(new TextBlock
            {
                Text = val,
                FontFamily = Theme.HeadingFont,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Brush(valColor),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            s.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = Theme.BodyFont,
                FontSize = 10.5,
                Foreground = Theme.Brush(Theme.Ash),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            });
            return s;
        }

        var c0 = StatCell("Установлено файлов", filesCount.ToString(), Theme.Bone);
        var c1 = StatCell("Версия пакета", "v" + version, Theme.MossBright);
        var c2 = StatCell("Целостность", "SHA-256 OK", Theme.MossBright);
        Grid.SetColumn(c0, 0);
        Grid.SetColumn(c1, 1);
        Grid.SetColumn(c2, 2);
        statsGrid.Children.Add(c0);
        statsGrid.Children.Add(c1);
        statsGrid.Children.Add(c2);
        statsCard.Child = statsGrid;
        center.Children.Add(statsCard);

        // Launch tip card
        var tipCard = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = Theme.Brush(Color.FromArgb(135, 16, 30, 21)),
            BorderBrush = Theme.Brush(Color.FromArgb(100, 114, 174, 98)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(13, 10, 13, 10)
        };
        var tipRow = new StackPanel { Orientation = Orientation.Horizontal };
        tipRow.Children.Add(Icons.Stroke(Icons.Shield, 16, Theme.MossBright, 1.9));
        tipRow.Children.Add(new TextBlock
        {
            Text = "Запустите игру через Steam — язык озвучки (Аудио) и язык надписей (Игровой процесс) переключаются независимо прямо в настройках игры.",
            FontFamily = Theme.BodyFont,
            FontSize = 11.2,
            LineHeight = 16,
            Foreground = Theme.Brush(Theme.Fog),
            TextWrapping = TextWrapping.Wrap,
            Width = 342,
            Margin = new Thickness(10, 0, 0, 0)
        });
        tipCard.Child = tipRow;
        center.Children.Add(tipCard);

        Grid.SetRow(center, 0);
        root.Children.Add(center);

        // Bottom buttons
        var btns = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        var btnDone = new ForestButton(ForestButton.Kind.SecondaryMoss, "ВЕРНУТЬСЯ В МЕНЮ", Icons.CheckCircle, false, 44, 12.5)
        {
            Margin = new Thickness(0, 0, 0, 9)
        };
        btnDone.SetIcon(Icons.CheckCircle, false, 16);
        btnDone.Click += (_, _) => ShowMainView();
        btns.Children.Add(btnDone);

        var btnClose = new ForestButton(ForestButton.Kind.GhostGlass, "Закрыть установщик", null, false, 38, 12);
        btnClose.Click += (_, _) => Close();
        btns.Children.Add(btnClose);

        Grid.SetRow(btns, 1);
        root.Children.Add(btns);

        SwapView(root, animate);
    }

    // =========================================================================
    // VIEW 5: UNINSTALL SCREEN (ЭКРАН УДАЛЕНИЯ ЛОКАЛИЗАЦИИ)
    // =========================================================================
    private void ShowUninstallView(bool animate = true)
    {
        var installed = Installer.ReadAllInstalledRecords(_gameDir);
        int fileCount = Installer.TotalInstalledFileCount(_gameDir);
        if (fileCount == 0) fileCount = 255;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Safety Warning Card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Component Removal Selection Card
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Config Checkbox Card
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Spacer
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Buttons

        // Header
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var btnBack = new ForestButton(ForestButton.Kind.GhostGlass, "", Icons.ArrowLeft, false, 30) { Width = 34, Margin = new Thickness(0, 0, 11, 0) };
        btnBack.SetIcon(Icons.ArrowLeft, false, 14);
        btnBack.Click += (_, _) => ShowMainView();
        header.Children.Add(btnBack);
        header.Children.Add(new TextBlock
        {
            Text = "УДАЛЕНИЕ ЛОКАЛИЗАЦИИ",
            FontFamily = Theme.HeadingFont,
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // Crimson-tinted safety card
        var warnCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Theme.Brush(Theme.CardBgDanger),
            BorderBrush = Theme.Brush(Theme.BorderCrimson),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 11, 14, 11),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var wStack = new StackPanel();
        var wHead = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
        wHead.Children.Add(Icons.Stroke(Icons.Alert, 16, Theme.CrimsonBright, 2.0));
        wHead.Children.Add(new TextBlock
        {
            Text = "Безопасное удаление по SHA-256",
            FontFamily = Theme.HeadingFont,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Color.FromRgb(252, 206, 200)),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        wStack.Children.Add(wHead);
        wStack.Children.Add(new TextBlock
        {
            Text = $"Удаляются только неизменённые файлы выбранных компонентов (всего в манифестах: {fileCount}). RedLoader, сторонние моды, файлы игры и сохранения остаются нетронутыми.",
            FontFamily = Theme.BodyFont,
            FontSize = 11.2,
            LineHeight = 16.5,
            Foreground = Theme.Brush(Color.FromRgb(224, 198, 192)),
            TextWrapping = TextWrapping.Wrap
        });
        warnCard.Child = wStack;
        Grid.SetRow(warnCard, 1);
        root.Children.Add(warnCard);

        // Component selection for uninstall
        var compCard = CreateGlassCard(new Thickness(14, 10, 14, 10));
        compCard.Margin = new Thickness(0, 0, 0, 10);
        var compStack = new StackPanel();
        compStack.Children.Add(new TextBlock
        {
            Text = "ВЫБЕРИТЕ КОМПОНЕНТЫ ДЛЯ УДАЛЕНИЯ",
            FontFamily = Theme.HeadingFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Ash),
            Margin = new Thickness(0, 0, 0, 8)
        });

        var uninstallChecks = new Dictionary<string, ForestCheckBox>(StringComparer.OrdinalIgnoreCase);
        foreach (var cid in Installer.AllUserComponents)
        {
            if (installed.TryGetValue(cid, out var rec))
            {
                var cb = new ForestCheckBox(
                    $"{Installer.ComponentDisplayTitle(cid)} (v{rec.version})",
                    $"{rec.files.Count} файлов по манифесту")
                {
                    IsChecked = true,
                    Margin = new Thickness(0, 0, 0, 7)
                };
                uninstallChecks[cid] = cb;
                compStack.Children.Add(cb);
            }
        }
        if (uninstallChecks.Count == 0)
        {
            compStack.Children.Add(new TextBlock
            {
                Text = "Установленные компоненты не найдены.",
                FontFamily = Theme.BodyFont,
                FontSize = 11.5,
                Foreground = Theme.Brush(Theme.Ash)
            });
        }
        compCard.Child = compStack;
        Grid.SetRow(compCard, 2);
        root.Children.Add(compCard);

        // Optional remove config checkbox card
        var optCard = CreateGlassCard(new Thickness(14, 10, 14, 10));
        var chkRemoveCfg = new ForestCheckBox(
            "Также удалить файлы настроек выбранных компонентов",
            @"UserData\SonsOfTheForestRU*.cfg");
        optCard.Child = chkRemoveCfg;
        Grid.SetRow(optCard, 3);
        root.Children.Add(optCard);

        // Buttons
        var btns = new StackPanel();
        var btnConfirmRemove = new ForestButton(ForestButton.Kind.PrimaryCrimson, "ПОДТВЕРДИТЬ УДАЛЕНИЕ", Icons.Trash, false, 44, 12.8)
        {
            Margin = new Thickness(0, 0, 0, 8),
            IsEnabled = uninstallChecks.Count > 0 && !_busy
        };
        btnConfirmRemove.SetIcon(Icons.Trash, false, 15);
        foreach (var cb in uninstallChecks.Values)
            cb.CheckedChanged += (_, _) => btnConfirmRemove.IsEnabled = !_busy && uninstallChecks.Values.Any(x => x.IsChecked);

        btnConfirmRemove.Click += async (_, _) =>
        {
            var toRemove = uninstallChecks.Where(kv => kv.Value.IsChecked).Select(kv => kv.Key).ToList();
            await StartUninstallAsync(toRemove, chkRemoveCfg.IsChecked);
        };
        btns.Children.Add(btnConfirmRemove);

        var btnCancel = new ForestButton(ForestButton.Kind.GhostGlass, "Отмена — оставить локализацию", null, false, 36, 11.8);
        btnCancel.Click += (_, _) => ShowMainView();
        btns.Children.Add(btnCancel);

        Grid.SetRow(btns, 5);
        root.Children.Add(btns);

        SwapView(root, animate);
    }

    // =========================================================================
    // ASYNC INSTALL / UNINSTALL / VERIFY WORKFLOWS
    // =========================================================================
    private async Task StartInstallAsync()
    {
        if (_busy) return;

        var pkg = Installer.ReadPackageInfo(_packageDir);
        var selected = GetSelectedAvailableComponents(pkg);
        if (selected.Count == 0)
        {
            _lastFeedbackError = true;
            _lastFeedback = "Выберите хотя бы один компонент для установки.";
            RefreshMainState();
            return;
        }

        // If RedLoader is missing, ask user consent via dedicated RedLoaderWindow first
        var reqRl = pkg?.RedLoaderVersion ?? RedLoaderManager.RecommendedVersion;
        var rl = RedLoaderManager.Inspect(_gameDir, reqRl);
        if (rl.CanAutoInstall)
        {
            var dlg = new RedLoaderWindow(_gameDir, reqRl, _redLoaderZipOverride) { Owner = this };
            _modalDimmer.Visibility = Visibility.Visible;
            bool? accepted;
            try
            {
                accepted = dlg.ShowDialog();
            }
            finally
            {
                _modalDimmer.Visibility = Visibility.Collapsed;
            }

            if (accepted != true || !dlg.InstalledSuccessfully)
            {
                RefreshMainState();
                return;
            }

            // Re-verify RedLoader before proceeding
            var postRl = RedLoaderManager.Inspect(_gameDir, reqRl);
            if (!postRl.IsReady)
            {
                _lastFeedbackError = true;
                _lastFeedback = "RedLoader не обнаружен после установки. Установка отменена.";
                RefreshMainState();
                return;
            }
        }

        _busy = true;
        _opCts?.Dispose();
        _opCts = new CancellationTokenSource();
        var installedNow = Installer.ReadAllInstalledRecords(_gameDir);
        _wasUpdate = selected.Any(cid => installedNow.ContainsKey(cid));

        BuildProgressView(
            _wasUpdate ? "ОБНОВЛЕНИЕ ЛОКАЛИЗАЦИИ" : "УСТАНОВКА ЛОКАЛИЗАЦИИ",
            new[]
            {
                "Проверка игровых файлов",
                "Скачивание компонентов",
                "Подготовка текстур (Alpha-Overlay → DDS)",
                "Подготовка видеороликов (рецепты → WebM)",
                "Установка озвучки и файлов модов",
                "Проверка целостности SHA-256",
                "Завершение установки"
            });

        var progress = new Progress<Installer.ProgressInfo>(info => ApplyProgress(info));
        string logMsg = "";
        try
        {
            var token = _opCts.Token;
            var summary = await Task.Run(() =>
            {
                var s = Installer.InstallComponents(_gameDir, _packageDir, selected, m => logMsg = m, progress, token);
                Thread.Sleep(240);
                return s;
            }, token);

            _lastInstalledFiles = summary.TotalFiles;
            _lastInstalledVersion = summary.DisplayVersion;
            _lastInstalledSummaryText = "Установлено: " + string.Join(" · ", summary.InstalledComponentVersions.Select(kv => $"{Installer.ComponentDisplayTitle(kv.Key)} v{kv.Value}"));
            _lastFeedbackError = false;
            _lastFeedback = string.IsNullOrEmpty(logMsg) ? _lastInstalledSummaryText : logMsg;
            _busy = false;
            _opCts?.Dispose();
            _opCts = null;
            ShowSuccessView(_lastInstalledFiles, _lastInstalledVersion, _wasUpdate);
        }
        catch (OperationCanceledException)
        {
            _busy = false;
            _opCts?.Dispose();
            _opCts = null;
            _lastFeedbackError = false;
            _lastFeedback = "Установка отменена пользователем. Выполнен безопасный откат.";
            ShowMainView();
        }
        catch (Exception ex)
        {
            _busy = false;
            _opCts?.Dispose();
            _opCts = null;
            _lastFeedbackError = true;
            _lastFeedback = "Ошибка установки (выполнен откат): " + ex.Message;
            ShowMainView();
        }
    }

    private async Task StartUninstallAsync(List<string> componentsToRemove, bool removeConfig)
    {
        if (_busy) return;
        _busy = true;

        BuildProgressView(
            "УДАЛЕНИЕ ЛОКАЛИЗАЦИИ",
            new[]
            {
                "Чтение манифестов installed_*.json",
                "Сверка SHA-256 и удаление неизменённых файлов",
                "Очистка пустых каталогов мода"
            });

        var progress = new Progress<Installer.ProgressInfo>(info => ApplyProgress(info));
        string logMsg = "";
        try
        {
            int removed = await Task.Run(() =>
            {
                var n = Installer.UninstallComponents(_gameDir, componentsToRemove, removeConfig, m => logMsg = m, progress);
                Thread.Sleep(220);
                return n;
            });
            _busy = false;
            _lastFeedbackError = false;
            _lastFeedback = string.IsNullOrEmpty(logMsg) ? $"Компоненты удалены (файлов: {removed})." : logMsg + ".";
            ShowMainView();
        }
        catch (Exception ex)
        {
            _busy = false;
            _lastFeedbackError = true;
            _lastFeedback = "Ошибка удаления: " + ex.Message;
            ShowMainView();
        }
    }

    private async Task CheckUpdatesUiAsync(bool allowInteractiveAuth = true)
    {
        if (_busy || _mainLogText == null) return;
        _mainLogText.Text = "Проверка обновлений на GitHub Releases...";
        _mainLogText.Foreground = Theme.Brush(Theme.IceBlue);
        var res = await UpdateChecker.CheckAsync(_gameDir);

        // Tier 3: Seamless interactive GitHub sign-in dialog for private repo testing (DPAPI encrypted, no manual env vars)
        if (res.Status == UpdateChecker.CheckStatus.PrivateRepoAuthRequired && allowInteractiveAuth)
        {
            _modalDimmer.Visibility = Visibility.Visible;
            bool signedIn = false;
            try
            {
                signedIn = GitHubAuth.ShowSignInDialog(this);
            }
            finally
            {
                _modalDimmer.Visibility = Visibility.Collapsed;
            }

            if (signedIn)
            {
                _mainLogText.Text = "Вход выполнен, проверяем обновления...";
                res = await UpdateChecker.CheckAsync(_gameDir);
            }
        }

        _lastFeedbackError = res.Status == UpdateChecker.CheckStatus.Error;
        _lastFeedback = res.Message;
        _mainLogText.Text = res.Message;
        _mainLogText.Foreground = Theme.Brush(res.Status switch
        {
            UpdateChecker.CheckStatus.UpdatesAvailable => Theme.IceBlue,
            UpdateChecker.CheckStatus.UpToDate => Theme.MossBright,
            UpdateChecker.CheckStatus.PrivateRepoAuthRequired => Theme.Amber,
            _ => Color.FromRgb(245, 148, 138)
        });
    }

    private async Task StartVerifyAsync()
    {
        if (_busy) return;
        _busy = true;

        BuildProgressView(
            "ПРОВЕРКА ЦЕЛОСТНОСТИ",
            new[]
            {
                "Сверка SHA-256 установленных файлов",
                "Анализ изменённых и отсутствующих файлов",
                "Формирование отчёта"
            });

        var progress = new Progress<Installer.ProgressInfo>(info => ApplyProgress(info));
        try
        {
            var rep = await Task.Run(() =>
            {
                var r = Installer.VerifyIntegrity(_gameDir, progress);
                Thread.Sleep(220);
                return r;
            });
            _busy = false;
            if (rep.Missing == 0 && rep.Modified == 0)
            {
                _lastFeedbackError = false;
                _lastFeedback = $"Целостность подтверждена: все {rep.Valid} из {rep.Total} файлов исправны (SHA-256 OK).";
            }
            else
            {
                _lastFeedbackError = rep.Missing > 0;
                _lastFeedback = $"Проверка: исправно {rep.Valid}/{rep.Total}, изменено {rep.Modified}, отсутствует {rep.Missing}.";
            }
            ShowMainView();
        }
        catch (Exception ex)
        {
            _busy = false;
            _lastFeedbackError = true;
            _lastFeedback = "Ошибка проверки: " + ex.Message;
            ShowMainView();
        }
    }

    // =========================================================================
    // SHARED UI HELPERS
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

    private static UIElement CreateDiagRow(string label, string value, bool ok, bool neutralWhenFalse = false, bool isLast = false)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, isLast ? 0 : 7) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        Color iconColor = ok ? Theme.MossBright : (neutralWhenFalse ? Theme.Ash : Theme.Amber);
        string iconData = ok ? Icons.CheckCircle : (neutralWhenFalse ? Icons.Shield : Icons.Alert);
        left.Children.Add(Icons.Stroke(iconData, 14, iconColor, 1.9));
        left.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = Theme.BodyFont,
            FontSize = 11.8,
            Foreground = Theme.Brush(Theme.Fog),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(left);

        row.Children.Add(new TextBlock
        {
            Text = value,
            FontFamily = Theme.BodyFont,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Foreground = Theme.Brush(ok ? Theme.Bone : (neutralWhenFalse ? Theme.Ash : Theme.Amber)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        return row;
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    internal static ImageSource LoadEmbeddedAppIcon()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("SonsOfTheForestRU.Setup.app.ico");
            if (s == null) return null;
            var dec = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var best = dec.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
            best?.Freeze();
            return best;
        }
        catch { return null; }
    }

    private sealed class Win32Owner : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; }
        public Win32Owner(IntPtr handle) => Handle = handle;
    }

    // =========================================================================
    // SCREENSHOT CAPTURE MODE (--shot <pathOrPrefix>)
    // =========================================================================
    public void CaptureAndClose(string outputPath, double? dpiOverride = null)
    {
        Topmost = true;
        Loaded += (_, _) =>
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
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

                    string pngTarget = outputPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        ? outputPath
                        : outputPath + "_screen.png";

                    bool capturedScreen = false;
                    if (!dpiOverride.HasValue)
                    {
                        try
                        {
                            var shellOrigin = _shell.PointToScreen(new Point(0, 0));
                            using var bmp = new System.Drawing.Bitmap(pxW, pxH);
                            using (var g = System.Drawing.Graphics.FromImage(bmp))
                                g.CopyFromScreen((int)Math.Round(shellOrigin.X), (int)Math.Round(shellOrigin.Y), 0, 0, new System.Drawing.Size(pxW, pxH));
                            bmp.Save(pngTarget, ImageFormat.Png);
                            capturedScreen = true;
                        }
                        catch { capturedScreen = false; }
                    }

                    // Render live WPF visual via RenderTargetBitmap (exact DirectX/WPF compositor output)
                    var renderFile = capturedScreen
                        ? (outputPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? null : outputPath + "_render.png")
                        : pngTarget;

                    if (renderFile != null)
                    {
                        // Temporarily detach DropShadowEffect so VisualBrush maps exact 0..ShellWidth x 0..ShellHeight without shadow offset clipping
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
                            using var fs = File.Create(renderFile);
                            enc.Save(fs);
                        }
                        finally
                        {
                            _shell.Effect = savedEffect;
                        }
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
