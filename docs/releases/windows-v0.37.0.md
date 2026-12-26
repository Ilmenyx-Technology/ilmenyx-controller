<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
<!-- SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology) -->
**English below.**

Primeira versão do Ilmenyx Controller para **Windows**, com uma função só: a seção de **Jogos**. Diagnóstico, monitor, benchmarks e as demais
ferramentas continuam exclusivos do Linux, cuja versão mais recente é a [0.36.0](https://github.com/Ilmenyx-Technology/ilmenyx-controller/releases/tag/v0.36.0).

> **Pré-lançamento.** Desenvolvido e usado num único PC (Windows 10 22H2, Intel Iris Xe). O que falta testar está no fim desta página e em `Sem_teste.md`.

## Baixar
| Arquivo | Para quem |
|---|---|
| `Ilmenyx-Controller-0.37.0-windows-x64.zip` | Windows 10 e 11 de 64 bits. Extraia a pasta inteira e abra `Ilmenyx Controller.exe`. Não precisa do .NET nem de administrador. |

**Confira o arquivo** no PowerShell, na pasta do download, e compare com o conteúdo do `.sha256`:

```powershell
(Get-FileHash .\Ilmenyx-Controller-0.37.0-windows-x64.zip -Algorithm SHA256).Hash.ToLower()
```

O programa ainda **não tem assinatura digital**, então o SmartScreen pode mostrar "O Windows protegeu o computador". Se o SHA-256 não for igual, não abra.
Não é preciso desligar nenhuma proteção. Os arquivos desta versão também não têm assinatura GPG.

**Desinstalar:** apague a pasta do programa. Os dados ficam em `%APPDATA%\Ilmenyx` e `%LOCALAPPDATA%\Ilmenyx`. Não há atualização automática no Windows.

## O que tem
- **Biblioteca** com Steam, GOG, Epic, Riot e qualquer `.exe` adicionado à mão; ocultar jogos, atalhos na área de trabalho e no Menu Iniciar.
- **Conquistas** da Steam e de cópias com emulador, com aviso do próprio Ilmenyx por cima do jogo.
- **Ajustes por jogo:** janela, resolução, argumentos, programas abertos junto, perfil de energia, tela cheia sem borda (Unity e Unreal) e aviso de componente que falta
  (Visual C++, DirectX).
- **Controles:** Xbox, DualShock 4, DualSense, Switch Pro e genéricos: teste, vibração e bateria quando o controle permite, navegação da janela e atalho.
  **Controle como teclado e mouse** por jogo, sem driver.
- **Modo sofá**, para TV e controle, e **painel Pausa** por cima do jogo.
- **Coleções**, **O que jogar hoje?** e **Diário** das sessões.
- **Medição de FPS** pelos registros do próprio Windows, sem entrar no jogo. Pede permissão uma única vez, com Desfazer.
- **"Meu PC roda isso?"** e **imagens separadas** para a biblioteca e o banner.
- Interface em português, inglês e espanhol. Sem telemetria.

## Limites
- Em **tela cheia exclusiva** nenhum aviso aparece por cima do jogo, e o painel Pausa pode ficar escondido. Use janela ou tela cheia sem borda.
- Não há emulação de Xbox, contador de FPS na tela nem conquistas de cópias da GOG.
- O jogo continua vendo o controle original: com o controle como teclado e mouse, um jogo que já aceita controle pode receber o comando em dobro.
- Controle como teclado e mouse fica escondido nos jogos da Riot. Não use em outros jogos com antitrapaça.
- O painel Pausa não pausa o jogo.
- Medir FPS é leitura passiva, mas não há declaração oficial das empresas de antitrapaça sobre isso. Dá para desligar por jogo.

## NÃO TESTADO (`Sem_teste.md`)
- **WIN-LIB-01 e WIN-RIOT-01:** jogos reais da Epic e da GOG detectados pela loja; abrir jogos da Riot.
- **WIN-UI-01:** uso prolongado de todas as páginas com jogos das quatro lojas.
- **WIN-ACH-01 e WIN-TOAST-01:** conquista real de jogo da Steam; aviso sobre outros jogos além do Hollow Knight.
- **WIN-BORDERLESS-01 e WIN-CFG-01:** tela cheia sem borda em Unity 2018+ e Unreal; argumentos em jogos Unreal e Source.
- **WIN-CLOSE-01:** jogo que ignora o pedido de fechar.
- **WIN-PAD-01 a 03:** Xbox 360 sem fio, DualShock 4 por USB, Switch Pro e genéricos reais. Xbox 360 por cabo e DualShock 4 por Bluetooth foram aprovados.
- **WIN-RUNTIME-01, WIN-POWER-01 e WIN-KBM-01:** jogos x86 ou com DirectX antigo; plano Alto desempenho e notebook na bateria; controle como teclado e mouse em jogo real.
- **WIN-LNK-01, WIN-HW-01 e WIN-BUG-01:** abrir jogo por um atalho real; placas dedicadas, AMD e NVIDIA; "Relatar um problema".
- **WIN-FPS-01:** jogos reais, Direct3D 12, Vulkan e PC com duas placas.
- **WIN-PANEL-01 e SOFA-01:** painel Pausa sobre jogo real; modo sofá numa TV, com dois monitores e controle físico.
- **COL-01, DIARIO-01 e LIB-COVER-01:** coleções, sorteio e diário em uso real prolongado; capa por link e pela janela de escolher arquivo.
- **WIN-PKG-01:** Windows 11, outro PC e o arquivo baixado da internet (SmartScreen e antivírus).

---

## English

First Ilmenyx Controller release for **Windows**, with a single purpose: the **Games** section. Diagnostics, monitoring, benchmarks and every other tool
remain Linux-only; the latest Linux version is [0.36.0](https://github.com/Ilmenyx-Technology/ilmenyx-controller/releases/tag/v0.36.0).

> **Pre-release.** Developed and used on a single PC (Windows 10 22H2, Intel Iris Xe).

**Download:** `Ilmenyx-Controller-0.37.0-windows-x64.zip`, for 64-bit Windows 10 and 11. Extract the whole folder and open `Ilmenyx Controller.exe`; no .NET install and
no administrator needed. Check it in PowerShell against the `.sha256` file:

```powershell
(Get-FileHash .\Ilmenyx-Controller-0.37.0-windows-x64.zip -Algorithm SHA256).Hash.ToLower()
```

The program has **no digital signature** yet, so SmartScreen may show "Windows protected your PC". If the SHA-256 differs, do not open it. There is no need to turn any
protection off. These files are not GPG-signed either.

**Uninstall:** delete the program folder. Your data stays in `%APPDATA%\Ilmenyx` and `%LOCALAPPDATA%\Ilmenyx`. There is no automatic update on Windows.

**What's in it:** a library with Steam, GOG, Epic, Riot and any `.exe` you add; Steam and emulator achievements with Ilmenyx's own toast; per-game settings (window, resolution,
arguments, companion programs, power profile, borderless, missing Visual C++/DirectX notice); controllers (test, vibration, battery, window navigation) and controller as
keyboard and mouse; couch mode; a Pause panel over the game; collections, "What to play today?" and a play diary; FPS measurement through Windows' own event records, with a
one-time permission you can undo; "Can my PC run it?"; separate library and banner images. Portuguese, English and Spanish. No telemetry.

**Limits:** nothing can show over a game in **exclusive** fullscreen; no Xbox emulation, on-screen FPS counter or GOG achievements; with controller as keyboard and mouse the game
still sees the original pad; do not use that mapping in games with anti-cheat; the Pause panel does not pause the game; no anti-cheat vendor has an official statement on
this kind of FPS measurement.

**Not yet tested:** real Epic and GOG store games and launching Riot games; a real Steam achievement; borderless in Unity 2018+ and Unreal; wireless Xbox 360, wired DualShock 4,
Switch Pro and generic pads; controller as keyboard and mouse in a real game; the High performance power plan; opening a game from a real shortcut; dedicated, AMD and NVIDIA
graphics cards; FPS in real games, Direct3D 12, Vulkan and dual-GPU PCs; the Pause panel over a real game; couch mode on a TV; long real use of collections and the diary; covers from
a link; Windows 11, other PCs and SmartScreen or antivirus reactions to the downloaded file. Details: `Sem_teste.md` (Portuguese).
