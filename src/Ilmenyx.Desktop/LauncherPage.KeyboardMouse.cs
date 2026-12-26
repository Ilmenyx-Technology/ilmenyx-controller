// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Ilmenyx.Core;

namespace Ilmenyx.Desktop;

/// <summary>Game drawer, "Controle" section: "Controle como teclado e mouse" (non-Steam games). Method: docs/controles.md.</summary>
public sealed partial class LauncherPage
{
    private readonly StackPanel kbmBox = new() { Name = "LKbmBox", Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel kbmBody = new() { Name = "LKbmBody", Spacing = 10 };
    private readonly ToggleSwitch kbmSwitch = new() { Name = "LKbmSwitch", OnContent = L.T("Ligado"), OffContent = L.T("Desligado"), FontSize = 12.5 };
    private readonly TextBlock kbmNote = new() { Name = "LKbmNote", FontSize = 11, Foreground = Palette.Faint, TextWrapping = TextWrapping.Wrap };
    private Action<Action<GameProfile>>? kbmChosen;
    private Button? kbmCapturing;

    private static readonly (string Label, StickMode Mode)[] KbmModes =
        [("WASD", StickMode.Wasd), ("Setas", StickMode.Arrows), ("Quatro teclas", StickMode.Keys), ("Mouse", StickMode.Mouse), ("Roda do mouse", StickMode.Wheel), ("Nada", StickMode.None)];

    private void BuildKeyboardMouseEditor(Action<Action<GameProfile>> chosen)
    {
        kbmChosen = chosen;
        kbmSwitch.IsCheckedChanged += (_, _) =>
        {
            if (loading || profile is null) return;
            bool on = kbmSwitch.IsChecked == true;
            chosen(p =>
            {
                p.KeyboardMouseOn = on;
                if (on) { p.EmulateAs = null; if (p.KeyboardMouseMap is not { Count: > 0 }) p.KeyboardMouseMap = KeyboardMouseConfig.Preset(KeyboardMouseConfig.FirstPerson).ToMap(); } // the two never run together
            });
            ShowKeyboardMouse(profile);
        };
        AutomationProperties.SetName(kbmSwitch, L.T("Controle como teclado e mouse"));
        var head = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(new TextBlock { Text = L.T("TECLADO E MOUSE PELO CONTROLE"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Faint, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(kbmSwitch, 1); head.Children.Add(kbmSwitch);
        kbmNote.Text = OperatingSystem.IsWindows()
            ? L.T("O controle age como teclado e mouse só com este jogo, aberto pelo Ilmenyx, em primeiro plano; em outra janela, nada é digitado. O jogo continua vendo o controle: se ele já aceita controle, os comandos podem sair em dobro. Não vale para jogos abertos como administrador. Não use em jogos com antitrapaça.")
            : L.T("O controle age como teclado e mouse só enquanto este jogo, aberto pelo Ilmenyx, estiver em execução; o controle original fica escondido do jogo e volta ao fechar. Com isto ligado, a emulação de Xbox fica desligada neste jogo. Precisa da permissão do /dev/uinput (veja Controles, aba Emular).");
        kbmBox.Children.Add(head); kbmBox.Children.Add(kbmNote); kbmBox.Children.Add(kbmBody);
    }

    /// <summary>Syncs the section with the profile (no saving): switch, editor, and which of this and the Xbox emulation shows.</summary>
    private void ShowKeyboardMouse(GameProfile p)
    {
        var g = current; bool steam = g?.IsSteam == true, on = p.KeyboardMouseOn;
        bool was = loading; loading = true;
        kbmBox.IsVisible = !steam; kbmSwitch.IsChecked = on; kbmBody.IsVisible = on;
        emuBox.IsVisible = !steam && !on;
        if (on) { emuChips?.Select(""); RebuildKeyboardMouse(p); }
        kbmCapturing = null;
        loading = was;
    }

    private void RebuildKeyboardMouse(GameProfile p)
    {
        var chosen = kbmChosen!; var cfg = KeyboardMouseConfig.Parse(p.KeyboardMouseMap);
        kbmBody.Children.Clear();
        void Edit(Func<KeyboardMouseConfig, KeyboardMouseConfig> f, bool rebuild = true)
        {
            chosen(pr => { var m = f(KeyboardMouseConfig.Parse(pr.KeyboardMouseMap)).ToMap(); pr.KeyboardMouseMap = m.Count == 0 ? null : m; });
            if (rebuild && profile is not null) ShowKeyboardMouse(profile);
        }
        Button Pill(string name, string label, Action act)
        {
            var b = new Button { Name = name, Content = label, FontSize = 11, Padding = new Thickness(11, 4), CornerRadius = new CornerRadius(IlmenyxTheme.Pill), Background = Palette.Card, Foreground = Palette.Muted, BorderBrush = Palette.Line, BorderThickness = new Thickness(1) };
            b.Click += (_, _) => act(); return b;
        }
        var presets = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var (id, label) in KeyboardMouseConfig.Presets) { var pid = id; presets.Children.Add(Pill("LKbmPreset_" + id, L.T(label), () => Edit(_ => KeyboardMouseConfig.Preset(pid)))); }
        presets.Children.Add(Pill("LKbmReset", L.T("Restaurar perfil"), () => { chosen(pr => { pr.KeyboardMouseOn = false; pr.KeyboardMouseMap = null; }); if (profile is not null) ShowKeyboardMouse(profile); }));
        kbmBody.Children.Add(Section(L.T("MODELOS"), presets));

        kbmBody.Children.Add(StickRow(KeyboardMouseConfig.LeftStickKey, L.T("Analógico esquerdo"), cfg.Left, (c, b) => c with { Left = b }, Edit));
        kbmBody.Children.Add(StickRow(KeyboardMouseConfig.RightStickKey, L.T("Analógico direito"), cfg.Right, (c, b) => c with { Right = b }, Edit));
        kbmBody.Children.Add(StickRow(KeyboardMouseConfig.DPadKey, L.T("Direcional"), cfg.DPad, (c, b) => c with { DPad = b }, Edit));

        var grid = new WrapPanel { ItemSpacing = 14, LineSpacing = 8 };
        foreach (var btn in KeyboardMouseConfig.MappableButtons)
        {
            string name = btn; string? key = cfg.Buttons.GetValueOrDefault(btn);
            void Assign(string? k) => Edit(c => { var d = new Dictionary<string, string>(c.Buttons); if (k is null) d.Remove(name); else d[name] = k; return c with { Buttons = d }; });
            var field = KeyField("LKbmKey_" + btn, KbmButtonLabel(btn), key, Assign);
            var menu = new Button { Name = "LKbmMouse_" + btn, Content = L.T("Mouse"), FontSize = 11, Padding = new Thickness(8, 4), Background = Palette.Card, Foreground = Palette.Muted, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(IlmenyxTheme.ControlRadius) };
            AutomationProperties.SetName(menu, L.T($"Botão do mouse para {KbmButtonLabel(btn)}")); ToolTip.SetTip(menu, L.T("Botão do mouse ou limpar"));
            var fly = new MenuFlyout();
            foreach (var (mk, ml) in new[] { (KbmKeys.MouseLeft, L.T("Mouse esquerdo")), (KbmKeys.MouseRight, L.T("Mouse direito")), (KbmKeys.MouseMiddle, L.T("Mouse do meio")) })
            { var mi = new MenuItem { Header = ml, Name = "LKbmMouse_" + btn + "_" + mk }; var k2 = mk; mi.Click += (_, _) => Assign(k2); fly.Items.Add(mi); }
            var clear = new MenuItem { Header = L.T("Nenhum"), Name = "LKbmMouse_" + btn + "_none" }; clear.Click += (_, _) => Assign(null); fly.Items.Add(clear);
            menu.Flyout = fly;
            grid.Children.Add(new StackPanel { Spacing = 2, Children = { new TextBlock { Text = KbmButtonLabel(btn), FontSize = 11, Foreground = Palette.Muted }, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { field, menu } } } });
        }
        kbmBody.Children.Add(Section(L.T("BOTÕES"), grid, L.T("Clique no campo e aperte a tecla; Esc cancela. Os gatilhos contam como apertados a partir da metade.")));
    }

    private static Control Section(string title, Control body, string? hint = null)
    {
        var s = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Faint } } };
        if (hint is not null) s.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = Palette.Faint, TextWrapping = TextWrapping.Wrap });
        s.Children.Add(body); return s;
    }

    private static string KbmButtonLabel(string b) => b switch
    {
        GamepadButtons.L2 => "LT (L2)", GamepadButtons.R2 => "RT (R2)", GamepadButtons.Select => L.T("Select (View/Share)"), GamepadButtons.Start => L.T("Start (Menu/Options)"),
        GamepadButtons.Guide => L.T("Home (Guide)"), _ => ControllerEmulationModel.ButtonLabel(b),
    };

    private Control StickRow(string id, string label, StickBinding b, Func<KeyboardMouseConfig, StickBinding, KeyboardMouseConfig> set, Action<Func<KeyboardMouseConfig, KeyboardMouseConfig>, bool> edit)
    {
        var mode = new ComboBox { Name = "LKbmMode_" + id, ItemsSource = KbmModes.Select(m => L.T(m.Label)).ToList(), SelectedIndex = Array.FindIndex(KbmModes, m => m.Mode == b.Mode), MinWidth = 150, FontSize = 12 };
        AutomationProperties.SetName(mode, label);
        mode.SelectionChanged += (_, _) =>
        {
            if (loading || mode.SelectedIndex < 0) return;
            var m = KbmModes[mode.SelectedIndex].Mode; if (m == b.Mode) return;
            edit(c => set(c, m switch { StickMode.Keys => new(m, ["I", "J", "K", "L"]), StickMode.Mouse => new(m, [], 5, false), _ => new(m, []) }), true);
        };
        var line = new WrapPanel { ItemSpacing = 10, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(mode);
        if (b.Mode == StickMode.Keys)
            for (int i = 0; i < 4; i++)
            {
                int idx = i; string dir = new[] { "↑", "←", "↓", "→" }[i];
                line.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new TextBlock { Text = dir, Foreground = Palette.Muted, VerticalAlignment = VerticalAlignment.Center },
                    KeyField($"LKbmKeys_{id}_{i}", L.T($"{label}, direção {dir}"), b.Keys[i], k => { if (k is null) return; var ks = b.Keys.ToList(); ks[idx] = k; edit(c => set(c, b with { Keys = ks }), true); }) } });
            }
        if (b.Mode == StickMode.Mouse)
        {
            var sens = new Slider { Name = "LKbmSens_" + id, Minimum = StickBinding.MinSensitivity, Maximum = StickBinding.MaxSensitivity, Value = b.Sensitivity, TickFrequency = 1, IsSnapToTickEnabled = true, MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(sens, L.T($"Sensibilidade, {label}"));
            var txt = new TextBlock { Text = L.T($"Sensibilidade {b.Sensitivity}"), FontSize = 12, Foreground = Palette.Muted, VerticalAlignment = VerticalAlignment.Center, MinWidth = 96 };
            var inv = new CheckBox { Name = "LKbmInvert_" + id, Content = L.T("Inverter vertical"), IsChecked = b.InvertY, FontSize = 12 };
            // The two change the profile without rebuilding the editor, so a drag on the slider is not interrupted.
            var cur = b;
            sens.PropertyChanged += (_, e) => { if (e.Property != RangeBase.ValueProperty || loading) return; cur = cur with { Sensitivity = (int)Math.Round(sens.Value) }; txt.Text = L.T($"Sensibilidade {cur.Sensitivity}"); var v = cur; edit(c => set(c, v), false); };
            inv.IsCheckedChanged += (_, _) => { if (loading) return; cur = cur with { InvertY = inv.IsChecked == true }; var v = cur; edit(c => set(c, v), false); };
            line.Children.Add(txt); line.Children.Add(sens); line.Children.Add(inv);
        }
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label, FontSize = 11, Foreground = Palette.Muted }, line } };
    }

    /// <summary>A button that shows the key and, once clicked, takes the next key press (Esc cancels, leaving it as it was).</summary>
    private Button KeyField(string name, string accessible, string? key, Action<string?> assign)
    {
        string Shown() => key is null ? "—" : KbmKeys.Label(key);
        var b = new Button { Name = name, Content = Shown(), MinWidth = 84, FontSize = 12, Padding = new Thickness(10, 4), Background = Palette.Hover, Foreground = Palette.Fg, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(IlmenyxTheme.ControlRadius), HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(b, accessible + ": " + Shown());
        void End() { if (kbmCapturing != b) return; kbmCapturing = null; b.Content = Shown(); b.BorderBrush = Palette.Line; }
        b.Click += (_, _) =>
        {
            if (kbmCapturing == b) return;
            kbmCapturing = b; b.Content = L.T("Aperte uma tecla…"); b.BorderBrush = Palette.Accent; b.Focus();
        };
        b.AddHandler(InputElement.KeyDownEvent, (object? _, KeyEventArgs e) =>
        {
            if (kbmCapturing != b) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { End(); return; }
            if (KbmKeyNames.From(e.Key) is not { } n) return;
            End(); assign(n);
        }, RoutingStrategies.Tunnel);
        b.LostFocus += (_, _) => End();
        return b;
    }
}

/// <summary>Avalonia key to the profile's key name (see <see cref="KbmKeys"/>); null for keys the virtual keyboard does not offer.</summary>
public static class KbmKeyNames
{
    public static string? From(Key k)
    {
        string? n = k switch
        {
            >= Key.A and <= Key.Z => k.ToString(),
            >= Key.D0 and <= Key.D9 => ((int)k - (int)Key.D0).ToString(System.Globalization.CultureInfo.InvariantCulture),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)k - (int)Key.NumPad0).ToString(System.Globalization.CultureInfo.InvariantCulture),
            >= Key.F1 and <= Key.F12 => k.ToString(),
            Key.Space => "Space", Key.Enter => "Enter", Key.Tab => "Tab", Key.Back => "Backspace", Key.Escape => "Esc",
            Key.LeftShift or Key.RightShift => "Shift", Key.LeftCtrl or Key.RightCtrl => "Ctrl", Key.LeftAlt or Key.RightAlt => "Alt",
            Key.Up => "Up", Key.Down => "Down", Key.Left => "Left", Key.Right => "Right",
            Key.Home => "Home", Key.End => "End", Key.PageUp => "PageUp", Key.PageDown => "PageDown", Key.Insert => "Insert", Key.Delete => "Delete",
            _ => null,
        };
        return KbmKeys.IsKey(n) ? n : null;
    }
}
