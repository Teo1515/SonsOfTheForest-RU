using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Zero-secret GitHub authentication helper for private testing while keeping public releases 100% zero-auth.
/// Resolution order (never embeds any token in the EXE):
///   1. Runtime environment variable (SOTF_RU_GH_TOKEN / GITHUB_TOKEN) for CI/automation
///   2. Encrypted Windows DPAPI local session (%LocalAppData%\SonsOfTheForestRU\auth.dat, CurrentUser scope)
///   3. Automatic silent lookup from Windows Git Credential Manager (git credential fill) or GitHub CLI (gh auth token)
///   4. Optional interactive dark-forest sign-in dialog (for private testers without Git installed)
/// </summary>
public static class GitHubAuth
{
    public const string CreateTokenUrl = "https://github.com/settings/personal-access-tokens/new";

    private static readonly System.Text.RegularExpressions.Regex SecretPattern =
        new(@"(?:gh[pousr]_[A-Za-z0-9_]{12,}|github_pat_[A-Za-z0-9_]{20,}|Bearer\s+[A-Za-z0-9_\-\.]{12,})",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Redacts any GitHub tokens or Bearer headers so credentials can never leak into UI or logs.</summary>
    public static string ScrubSecrets(string text) =>
        string.IsNullOrEmpty(text) ? text : SecretPattern.Replace(text, "[REDACTED]");

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SonsOfTheForestRU.Setup.DPAPI.v1");

    public static string AuthFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SonsOfTheForestRU", "auth.dat");

    public static string ResolveTokenSilent(bool allowGitCredentialManager = true)
    {
        // 1. Optional runtime environment variables
        var env = Environment.GetEnvironmentVariable("SOTF_RU_GH_TOKEN");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        env = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();

        // 2. Windows DPAPI-encrypted local session cache
        var cached = LoadDpapiToken();
        if (!string.IsNullOrWhiteSpace(cached)) return cached;

        // 3. Silent lookup via Windows Git Credential Manager / gh CLI (0 clicks on dev/tester PCs!)
        if (allowGitCredentialManager)
        {
            var gcm = TryReadGitCredentialManager();
            if (!string.IsNullOrWhiteSpace(gcm)) return gcm;
            var gh = TryReadGhCliToken();
            if (!string.IsNullOrWhiteSpace(gh)) return gh;
        }

        return null;
    }

    public static void SaveDpapiToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(AuthFilePath));
        byte[] plain = Encoding.UTF8.GetBytes(token.Trim());
        byte[] enc = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(AuthFilePath, enc);
    }

    public static string LoadDpapiToken()
    {
        if (!File.Exists(AuthFilePath)) return null;
        try
        {
            byte[] enc = File.ReadAllBytes(AuthFilePath);
            byte[] plain = ProtectedData.Unprotect(enc, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain).Trim();
        }
        catch { return null; }
    }

    public static void ClearDpapiToken()
    {
        try { if (File.Exists(AuthFilePath)) File.Delete(AuthFilePath); } catch { }
    }

    private static string TryReadGitCredentialManager()
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "credential fill",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            // Never trigger interactive credential prompt popups during silent check
            p.StartInfo.Environment["GCM_INTERACTIVE"] = "never";
            p.StartInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
            p.Start();
            p.StandardInput.Write("protocol=https\nhost=github.com\n\n");
            p.StandardInput.Close();
            if (!p.WaitForExit(2500))
            {
                try { p.Kill(true); } catch { }
                return null;
            }
            if (p.ExitCode != 0) return null;
            foreach (var line in p.StandardOutput.ReadToEnd().Split('\n'))
            {
                var t = line.Trim();
                if (t.StartsWith("password=", StringComparison.Ordinal))
                    return t["password=".Length..].Trim();
            }
        }
        catch { }
        return null;
    }

    private static string TryReadGhCliToken()
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "gh",
                    Arguments = "auth token",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            p.Start();
            if (!p.WaitForExit(2000)) { try { p.Kill(true); } catch { } return null; }
            if (p.ExitCode != 0) return null;
            var tok = p.StandardOutput.ReadToEnd().Trim();
            return string.IsNullOrWhiteSpace(tok) ? null : tok;
        }
        catch { return null; }
    }

    /// <summary>
    /// Sleek dark-forest sign-in modal for private testing when Git Credential Manager is unavailable.
    /// Token is encrypted with Windows DPAPI (CurrentUser) and never stored in plaintext.
    /// </summary>
    public static bool ShowSignInDialog(Window owner)
    {
        var win = new Window
        {
            Title = "Авторизация GitHub (приватный доступ)",
            Width = 480,
            Height = 290,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner
        };

        bool saved = false;
        var shell = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = Theme.Brush(Theme.DeepForest),
            BorderBrush = Theme.Brush(Theme.BorderMoss),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(22, 18, 22, 18)
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = "ВХОД В ПРИВАТНЫЙ РЕПОЗИТОРИЙ GITHUB",
            FontFamily = Theme.HeadingFont,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Brush(Theme.Bone),
            Margin = new Thickness(0, 0, 0, 8)
        });
        sp.Children.Add(new TextBlock
        {
            Text = "Репозиторий пока приватный. После публичного релиза вход не потребуется.\nСоздайте Fine-Grained токен с минимальным правом «Contents: Read-only» — он сохранится зашифрованным через Windows DPAPI.",
            FontFamily = Theme.BodyFont,
            FontSize = 11.5,
            LineHeight = 16.5,
            Foreground = Theme.Brush(Theme.Fog),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var pwdBox = new PasswordBox
        {
            Height = 34,
            FontFamily = Theme.MonoFont,
            FontSize = 12,
            Foreground = Theme.Brush(Theme.Bone),
            Background = Theme.Brush(Theme.InputBg),
            BorderBrush = Theme.Brush(Theme.BorderSubtle),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 12)
        };
        sp.Children.Add(pwdBox);

        var btnOpen = new ForestButton(ForestButton.Kind.GhostGlass, "Открыть GitHub в браузере", Icons.External, false, 34, 11.5)
        {
            Margin = new Thickness(0, 0, 0, 10)
        };
        btnOpen.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(CreateTokenUrl) { UseShellExecute = true }); } catch { }
        };
        sp.Children.Add(btnOpen);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

        var btnOk = new ForestButton(ForestButton.Kind.PrimaryCrimson, "СОХРАНИТЬ И ВОЙТИ", Icons.Check, false, 38, 12);
        btnOk.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(pwdBox.Password)) return;
            SaveDpapiToken(pwdBox.Password);
            saved = true;
            win.DialogResult = true;
            win.Close();
        };
        Grid.SetColumn(btnOk, 0);
        row.Children.Add(btnOk);

        var btnCancel = new ForestButton(ForestButton.Kind.GhostGlass, "Отмена", null, false, 38, 11.5);
        btnCancel.Click += (_, _) => { win.DialogResult = false; win.Close(); };
        Grid.SetColumn(btnCancel, 2);
        row.Children.Add(btnCancel);

        sp.Children.Add(row);
        shell.Child = sp;
        win.Content = shell;
        win.ShowDialog();
        return saved;
    }
}
