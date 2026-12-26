// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Ilmenyx.Core;
using Ilmenyx.Platform.Linux;

namespace Ilmenyx.Desktop;

/// <summary>
/// Small "Bug" button with its own spot in a window (the sidebar footer of the main window, a bottom strip of the games window), never over page content. Its popover lists the general notices (what is still being tried out) and
/// offers "Relatar um problema": the user's mail program opens with a template and the optional basic info shown (and editable) in the popover.
/// Nothing is sent by the app. "Copiar informações" is the fallback when no mail program opens.
/// </summary>
public static class BugButton
{
    /// <summary>The general notices, in plain language; the details of each test live in Sem_teste.md in the repository.</summary>
    public static IReadOnlyList<string> Notices() =>
    [
        L.T("Algumas funções ainda estão em teste em certos hardwares (como placas AMD/NVIDIA e controles). Se algo não funcionar como esperado, conte para nós."),
        .. OperatingSystem.IsWindows() ? Array.Empty<string>() : [L.T("As notas e os FPS medidos aqui são do Ilmenyx e não são comparáveis aos de outros programas ou do Windows.")], // no scores or FPS on Windows
    ];

    /// <summary>The info collected for this machine (version, package format, distro, desktop, session); fixtures pass their own readers.</summary>
    public static BugInfo Info(Func<string, string?>? env = null, Func<string, string?>? readText = null) =>
        OperatingSystem.IsWindows() && env is null && readText is null ? new(ReleaseCheck.Current.ToString(), BugReport.WindowsFormat, Ilmenyx.Platform.Windows.WindowsHardware.SystemName(), null, null) :
        BugReport.Collect(ReleaseCheck.Current.ToString(), env ?? Environment.GetEnvironmentVariable, readText ?? ReadSmall);

    /// <summary>Windows: the registered mail program takes the mailto (same guard as the Linux path: only the report address).</summary>
    private static Task<bool> OpenMailWindows(string mailto, CancellationToken ct) => Task.Run(() =>
    {
        if (!mailto.StartsWith("mailto:" + BugReport.Address + "?", StringComparison.Ordinal) || mailto.Length > BugReport.MaxUriLength) throw new ArgumentException(L.T("Endereço de relato inválido."));
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(mailto) { UseShellExecute = true });
        return true;
    }, ct);

    private static string? ReadSmall(string path)
    {
        try { var f = new FileInfo(path); return f.Exists && f.Length <= 16384 ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The popover is its own opaque surface (the app's elevated Panel brush) with a border, not the translucent card brush, so nothing shows through it. Used by every flyout of the app that holds more than a menu.</summary>
    public static void OpaquePopover(Flyout flyout, Control content)
    {
        flyout.Opened += (_, _) =>
        {
            if (content.GetVisualAncestors().OfType<FlyoutPresenter>().FirstOrDefault() is { } pr)
            { pr.Background = Palette.Panel; pr.BorderBrush = Palette.Line; pr.BorderThickness = new Thickness(1); pr.CornerRadius = new CornerRadius(IlmenyxTheme.CardRadius); pr.Padding = new Thickness(16); }
        };
    }

    /// <summary>The button. <paramref name="corner"/> floats it at the bottom-right of its parent instead (only for a parent with room reserved there).</summary>
    /// <param name="openMail">Opens the mailto (default: xdg-open). Settable for fixtures, which never start a mail program.</param>
    /// <param name="info">Info of the machine (default: <see cref="Info"/>).</param>
    public static Button Create(Func<string, CancellationToken, Task<bool>>? openMail = null, Func<BugInfo>? info = null, bool corner = false)
    {
        openMail ??= (uri, ct) => OperatingSystem.IsWindows() ? OpenMailWindows(uri, ct) : DriverTools.OpenReportMailAsync(uri, ct);
        var button = new Button
        {
            Name = "BugButton", Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = corner ? VerticalAlignment.Bottom : VerticalAlignment.Center, Margin = corner ? new Thickness(0, 0, 14, 12) : new Thickness(0), Opacity = 0.7,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        UiKit.SetAction(button, Icons.Bug, L.T("Avisos e relatar problema"));
        button.PointerEntered += (_, _) => button.Opacity = 1; button.PointerExited += (_, _) => button.Opacity = 0.7;
        button.GotFocus += (_, _) => button.Opacity = 1; button.LostFocus += (_, _) => button.Opacity = 0.7;

        var infoBox = new TextBox { Name = "BugInfoText", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 84, MaxHeight = 140, FontSize = 12 };
        AutomationProperties.SetName(infoBox, L.T("Informações básicas que vão no e-mail (você pode editar)"));
        var include = new CheckBox { Name = "BugIncludeInfo", Content = L.T("Incluir informações básicas"), FontSize = 12, IsChecked = true };
        include.IsCheckedChanged += (_, _) => infoBox.IsEnabled = include.IsChecked == true;
        var status = new TextBlock { Name = "BugStatus", FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var report = UiKit.Primary("BtnBugReport", L.T("Relatar um problema"), 14, 7); report.FontSize = 12;
        var copy = new Button { Name = "BtnBugCopy", Content = L.T("Copiar informações"), FontSize = 12, Padding = new Thickness(14, 7) };

        var notices = new StackPanel { Name = "BugNotices", Spacing = 6 };
        foreach (var n in Notices()) notices.Children.Add(new TextBlock { Text = "• " + n, FontSize = 12.5, Foreground = Palette.Fg, TextWrapping = TextWrapping.Wrap });
        var panel = new StackPanel
        {
            Name = "BugPanel", Width = 360, Spacing = 8, Background = Palette.Panel,
            Children =
            {
                new TextBlock { Name = "BugTitle", Text = L.T("Avisos"), FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Palette.Fg }, notices,
                new Border { Height = 1, Background = Palette.Line, Margin = new Thickness(0, 4) },
                new TextBlock { Text = L.T("Relatar um problema abre o seu programa de e-mail com um modelo. Nada é enviado pelo Ilmenyx: você revisa e envia."), FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap },
                include, infoBox, new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { report, copy } }, status,
            },
        };
        var flyout = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight, Content = panel };
        panel.KeyDown += (_, e) => { if (e.Key == Key.Escape) { flyout.Hide(); e.Handled = true; } };
        button.Flyout = flyout;
        OpaquePopover(flyout, panel);
        flyout.Opening += (_, _) => { infoBox.Text = BugReport.InfoText((info ?? (() => Info()))()); status.IsVisible = false; };
        flyout.Closed += (_, _) => button.Focus();

        string Subject() => BugReport.Subject(ReleaseCheck.Current.ToString());
        string Body() => BugReport.Body(include.IsChecked == true ? infoBox.Text : null);
        void Say(string t) { status.Text = t; status.IsVisible = true; }
        report.Click += async (_, _) =>
        {
            if (BugReport.MailtoUri(Subject(), Body()) is not { } uri) { Say(L.T("O texto ficou grande demais para o e-mail. Apague parte das informações ou use Copiar informações.")); return; }
            bool ok; try { ok = await openMail(uri, CancellationToken.None); } catch (Exception e) when (e is ArgumentException or IOException or TimeoutException or System.ComponentModel.Win32Exception or OperationCanceledException) { ok = false; }
            Say(ok ? L.T("Abrimos o seu programa de e-mail. Revise e envie por lá.") : L.T("Nenhum programa de e-mail abriu. Use Copiar informações e cole no seu e-mail."));
        };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(button)?.Clipboard is not { } cb) { Say(L.T("Não foi possível copiar.")); return; }
            await cb.SetTextAsync(BugReport.PlainText(Subject(), Body()));
            Say(L.T($"Copiado. Envie para {BugReport.Address}."));
        };
        return button;
    }
}
