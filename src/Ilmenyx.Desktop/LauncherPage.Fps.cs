// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Ilmenyx.Core;
using Ilmenyx.Platform.Windows;

namespace Ilmenyx.Desktop;

/// <summary>"Medir FPS" on Windows: the permission Windows asks for, once, and how to undo it.</summary>
public sealed partial class LauncherPage
{
    /// <summary>The Windows permission; null (Linux, fixtures) offers nothing.</summary>
    public WindowsFpsPermission? FpsAccess { get; init; }
    private FpsPermissionInfo? fpsAccess;
    private bool fpsAccessReading, fpsAccessChanging;
    private readonly TextBlock fpsAccessText = new() { Name = "LFpsAccess", FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock fpsAccessResult = new() { Name = "LFpsAccessResult", FontSize = 13, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button fpsAllow = new() { Name = "BtnFpsAllow", Content = L.T("Permitir medição de FPS…"), FontSize = 12, Padding = new Thickness(14, 7) };
    private readonly Button fpsUndo = new() { Name = "BtnFpsUndo", Content = L.T("Desfazer a permissão…"), FontSize = 12, Padding = new Thickness(14, 7) };
    private readonly StackPanel fpsAccessBox = new() { Name = "LFpsAccessBox", Spacing = 8, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };

    private void BuildFpsAccess()
    {
        fpsAccessBox.Children.AddRange([fpsAccessText, new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { fpsAllow, fpsUndo } }, fpsAccessResult]);
        AutomationProperties.SetName(fpsAllow, L.T("Permitir medição de FPS")); AutomationProperties.SetName(fpsUndo, L.T("Desfazer a permissão de medir FPS"));
        AutomationProperties.SetLiveSetting(fpsAccessResult, AutomationLiveSetting.Polite);
        fpsAllow.Click += async (_, _) => await ChangeFpsAccessAsync(true); fpsUndo.Click += async (_, _) => await ChangeFpsAccessAsync(false);
    }

    private void UpdateMeasureWindows()
    {
        measureNote.Text = chkMeasure.IsChecked == true
            ? L.T("Lê do próprio Windows quando cada quadro aparece. Nada entra no jogo e nada é mostrado na tela.")
            : L.T("Desligado: este jogo não terá desempenho medido.");
        fpsAccessBox.IsVisible = FpsAccess is not null && fpsAccess is not null;
        if (fpsAccess is { } a)
        {
            fpsAccessText.Foreground = a.State is FpsPermission.Ready ? Palette.Muted : Palette.Fg;
            fpsAccessText.Text = a.State switch
            {
                FpsPermission.Ready => L.T("Permitido pelo Windows: os jogos abertos pelo Ilmenyx são medidos."),
                FpsPermission.SignOut => L.T("Falta um passo: saia da sua conta do Windows e entre de novo. Sair fecha os programas abertos, inclusive downloads."),
                FpsPermission.Refused => L.T("A sua conta tem a permissão, mas o Windows recusou a medição agora. Os jogos abrem normalmente, sem medir."),
                _ => L.T("O Windows ainda não permite medir. Vale para todos os jogos e só precisa ser feito uma vez. Sem isso, os jogos abrem normalmente, sem medir."),
            };
            fpsAllow.IsVisible = a.State == FpsPermission.Missing; fpsUndo.IsVisible = a.Member;
            fpsAllow.IsEnabled = fpsUndo.IsEnabled = !fpsAccessChanging;
        }
        else if (!fpsAccessReading) _ = ReadFpsAccessAsync();
    }

    private string MeasureValue(GameProfile p) => !p.MeasureFps ? L.T("Desligado") : fpsAccess?.State switch
    {
        FpsPermission.Missing => L.T("Falta permitir"), FpsPermission.SignOut => L.T("Falta sair e entrar"), FpsPermission.Refused => L.T("Recusado pelo Windows"), _ => L.T("Ligado"),
    };

    /// <summary>Why there is no number yet, in words that are true on Windows.</summary>
    private string NoFpsYet() => fpsAccess?.State switch
    {
        FpsPermission.Missing => L.T("Para medir, permita uma vez em Medir FPS, na seção Desempenho."),
        FpsPermission.SignOut => L.T("Permissão dada. Para começar a medir, saia da sua conta do Windows e entre de novo."),
        _ => L.T("A média aparece depois de você jogar abrindo o jogo pelo Ilmenyx, com Medir FPS ligado, por pelo menos 1 minuto."),
    };

    private async Task ReadFpsAccessAsync()
    {
        if (FpsAccess is not { } access) return;
        fpsAccessReading = true;
        try { fpsAccess = await Task.Run(access.Read); }
        finally { fpsAccessReading = false; }
        UpdateMeasure(); RefreshMeasured(); RefreshHub();
    }

    private async Task ChangeFpsAccessAsync(bool join)
    {
        if (FpsAccess is not { } access || fpsAccess is not { } before || fpsAccessChanging || owner() is not { } window) return;
        var how = (join ? fpsAllow : fpsUndo).Classes.Contains(":focus-visible") ? NavigationMethod.Directional : NavigationMethod.Unspecified; // keep the ring for a controller
        string text = join
            ? L.T($"O Windows só deixa medir os quadros de um jogo, sem entrar nele, a contas do grupo “{before.Group}”.") + "\n\n"
              + L.T($"• A sua conta do Windows ({Environment.UserName}) entra nesse grupo. Nada mais muda.") + "\n"
              + L.T("• O Windows pede a confirmação de administrador, uma única vez. Se a senha for de outra conta, quem entra no grupo continua sendo a sua.") + "\n"
              + L.T("• Só vale depois de sair da conta do Windows e entrar de novo. Sair da conta fecha todos os programas abertos, inclusive downloads: faça quando puder.") + "\n"
              + L.T("• Qualquer programa da sua conta passa a poder registrar a atividade de desempenho do sistema, como os programas que abrem e os arquivos que usam.") + "\n\n"
              + L.T("Dá para desfazer aqui mesmo, quando quiser.")
            : L.T($"A sua conta do Windows ({Environment.UserName}) sai do grupo “{before.Group}”, e o Ilmenyx deixa de medir o FPS dos jogos. As medições já feitas continuam guardadas.") + "\n\n"
              + L.T("• O Windows pede a confirmação de administrador.") + "\n"
              + L.T("• Só vale depois de sair da conta do Windows e entrar de novo. Sair da conta fecha todos os programas abertos, inclusive downloads: faça quando puder.");
        if (!await ConfirmDialog.AskAsync(window, join ? L.T("Permitir a medição de FPS?") : L.T("Desfazer a permissão?"), text, join ? L.T("Permitir") : L.T("Desfazer"), L.T("Cancelar"))) return;
        fpsAccessChanging = true; ShowResult(L.T("Aguardando a resposta à janela do Windows…")); UpdateMeasure();
        var result = FpsPermissionChange.Failed;
        try { result = await Task.Run(() => access.Change(join)); }
        finally { fpsAccessChanging = false; }
        await ReadFpsAccessAsync();
        ShowResult(result switch
        {
            FpsPermissionChange.Cancelled => L.T("Nada mudou: a confirmação do Windows foi recusada."),
            FpsPermissionChange.Failed => L.T("Nada mudou: o Windows não concluiu a alteração. É preciso a senha de uma conta de administrador deste PC."),
            _ when join => L.T("Pronto. Vale quando você sair da conta do Windows e entrar de novo."),
            _ => L.T("Permissão retirada. Vale quando você sair da conta do Windows e entrar de novo."),
        });
        (fpsAllow.IsVisible ? fpsAllow : fpsUndo.IsVisible ? fpsUndo : (Control)chkMeasure).Focus(how); // the button that was pressed may be gone

        void ShowResult(string message) { fpsAccessResult.Text = message; fpsAccessResult.IsVisible = true; Dispatcher.UIThread.Post(fpsAccessResult.BringIntoView, DispatcherPriority.Loaded); }
    }
}
