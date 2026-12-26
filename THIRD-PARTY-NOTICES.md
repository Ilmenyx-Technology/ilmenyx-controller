# Dependências de terceiros — inventário NuGet

Licenças declaradas nos manifests restaurados para aplicação e testes; não equivale à auditoria integral de binários.
O app Linux não inclui drivers, PawnIO, DLL Corsair ou assets RESET.
Avalonia.BuildServices excluído via ExcludeAssets=all / PrivateAssets=all; projeto MSBuild expandido conferido sem AvaloniaStats.

| Pacote | Versão | Licença declarada |
|---|---|---|
| Avalonia | 12.1.4 | MIT |
| Avalonia.Angle.Windows.Natives | 2.1.27548.20260419 | LICENSE (arquivo do pacote) |
| Avalonia.BuildServices | 11.3.2 | MIT |
| Avalonia.Desktop | 12.1.4 | MIT |
| Avalonia.Fonts.Inter | 12.1.4 | MIT (a fonte Inter em si: SIL OFL 1.1) |
| Avalonia.FreeDesktop | 12.1.4 | MIT |
| Avalonia.FreeDesktop.AtSpi | 12.1.4 | MIT |
| Avalonia.HarfBuzz | 12.1.4 | MIT |
| Avalonia.Native | 12.1.4 | MIT |
| Avalonia.Remote.Protocol | 12.1.4 | MIT |
| Avalonia.Skia | 12.1.4 | MIT |
| Avalonia.Themes.Fluent | 12.1.4 | MIT |
| Avalonia.Wayland | 12.1.4 | MIT |
| Avalonia.Win32 | 12.1.4 | MIT |
| Avalonia.X11 | 12.1.4 | MIT |
| HarfBuzzSharp | 8.3.1.3 | MIT |
| HarfBuzzSharp.NativeAssets.Linux | 8.3.1.3 | MIT |
| HarfBuzzSharp.NativeAssets.macOS | 8.3.1.3 | MIT |
| HarfBuzzSharp.NativeAssets.WebAssembly | 8.3.1.3 | MIT |
| HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.3 | MIT |
| MicroCom.Runtime | 0.11.6 | MIT |
| Microsoft.DotNet.PlatformAbstractions (via Silk.NET) | 3.1.6 | MIT |
| Microsoft.Extensions.DependencyModel (via Silk.NET) | 9.0.9 | MIT |
| Microsoft.CodeCoverage | 17.14.1 | MIT |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT |
| Microsoft.TestPlatform.ObjectModel | 17.14.1 | MIT |
| Microsoft.TestPlatform.TestHost | 17.14.1 | MIT |
| Newtonsoft.Json | 13.0.3 | MIT |
| NWayland | 0.11.0 | MIT |
| SkiaSharp | 3.119.4 | MIT |
| SkiaSharp.NativeAssets.Linux | 3.119.4 | MIT |
| SkiaSharp.NativeAssets.macOS | 3.119.4 | MIT |
| SkiaSharp.NativeAssets.WebAssembly | 3.119.4 | MIT |
| SkiaSharp.NativeAssets.Win32 | 3.119.4 | MIT |
| Silk.NET.Vulkan (e Silk.NET.Core, Silk.NET.Maths, Silk.NET.Vulkan.Extensions…) | 2.23.0 | MIT |
| Tmds.DBus.Protocol | 0.94.1 | MIT |
| xunit | 2.9.3 | Apache-2.0 |
| xunit.abstractions | 2.0.3 | consultar https://raw.githubusercontent.com/xunit/xunit/master/license.txt |
| xunit.analyzers | 1.18.0 | Apache-2.0 |
| xunit.assert | 2.9.3 | Apache-2.0 |
| xunit.core | 2.9.3 | Apache-2.0 |
| xunit.extensibility.core | 2.9.3 | Apache-2.0 |
| xunit.extensibility.execution | 2.9.3 | Apache-2.0 |
| xunit.runner.visualstudio | 3.0.2 | Apache-2.0 |

Manifest de licença em arquivo (ANGLE) deve acompanhar eventual redistribuição;
Skia/HarfBuzz incluem componentes nativos e avisos internos a revisar no empacotamento.
Pacotes de teste não devem compor distribuição do aplicativo.
Consulta NuGet --vulnerable --include-transitive nesta sessão não reportou pacotes vulneráveis;
isso não certifica ausência de falhas nem cobre o runtime/OS. Use patches oficiais atuais em produção.

Upstream MIT: Copyright (c) 2026 Gustavo (GustavoReset). Licença integral em LICENSES/MIT.txt e upstream/ResetExplode/LICENSE.
Drivers têm termos próprios; não autorizados pela MIT do aplicativo.


Fixture CPU: cpu-reference.bgra foi gerada de BenchRenderer.cs MIT do GustavoReset em resolução reduzida.
Metadados e atribuição acompanham a fixture. Original compilado somente pelo gerador opt-in em /tmp,
nunca pelos projetos Silex ou nos binários distribuíveis. Nenhuma nova dependência NuGet nesta fase.

Fixture complementar cpu-original-pixels.json: 16 pixels gerados da fonte MIT original inalterada,
com resolução/SPP originais e atribuição no JSON; não compõe recursos visuais do produto.


## smartmontools opcional

Silex pode invocar o executável smartctl já instalado, por opt-in somente leitura. Nenhum binário
ou código smartmontools é incorporado/redistribuído. O projeto possui licença GPL própria; veja
[fonte e licença](https://github.com/smartmontools/smartmontools). Instalação/redistribuição futura
exige revisão dos termos do pacote; MIT do Silex não relicencia a ferramenta externa.

## Algoritmos de RAM e fixture

MemoryBench.cs de RESET EXPLODE (GustavoReset, MIT, commit fixado) é a referência dos algoritmos
RAM adaptados para validação reduzida no Core. A atribuição permanece no runner e em LICENSES/MIT.txt.
O gerador MemoryReference compila apenas métodos RAM extraídos em temporário com dimensões menores;
nenhum método de I/O/driver é incluído. Fixture memory-reference.json é derivada dessa execução
limitada, não de métricas reais de desempenho. Não há certificação clean-room estrita.


## GameSim

GameSimStateEngine adapta métodos de GameSimBench.cs do RESET EXPLODE, copyright (c) 2026
Gustavo (GustavoReset), MIT, commit ce1d9b30518bbe75bb5e6cb792d1b1e365aaddd6. Aviso preservado
no código e em LICENSES/MIT.txt. Fixture gamesim-reference.json deriva da execução reduzida do original;
oracle em temporário não compõe distribuição. Sem assets originais, nova dependência ou
certificação clean-room estrita. Ver docs/gamesim-metodologia.md.


## Wayland nativo — 0.8.0

Avalonia e temas atualizados para 12.1.4, necessário para o backend nativo opt-in. Novo pacote
Avalonia.Wayland 12.1.4: MIT, copyright 2013–2026 The AvaloniaUI Project; repositório AvaloniaUI/Avalonia
commit 2d79ba55fae1b1e71c69f93a668080c9029e6a31. Dependência NWayland 0.11.0: MIT,
repositório kekekeks/NWayland commit 2c37c6f84c45e2e0428221b24ff486187e8ae873.
Manifests nuspec restaurados conferidos. SkiaSharp passa a 3.119.4 e HarfBuzzSharp a 8.3.1.3;
licenças declaradas MIT. Revisar avisos nativos completos no empacotamento, sem distribuição nesta tarefa.
Avalonia.BuildServices continua excluído dos assets/privado, com telemetria desativada.


Runner GameSim 0.9.0: medição/warmup adaptados de GameSimBench.cs MIT GustavoReset, com
aviso preservado no novo GameSimBenchmarkRunner.cs. Sem nova dependência; carga completa ainda
não executada. Metodologia e diferenças versionadas em docs/gamesim-completo.md.


## Componentes embutidos no pacote autocontido (0.28.0+)

| Componente | Versão | Licença | Observação |
|---|---|---|---|
| .NET runtime (Microsoft.NETCore.App) | 10.0.x | MIT | embutido por `--self-contained true`; avisos do runtime acompanham o pacote em `licenses/` |
| Microsoft.ICU.ICU4C.Runtime (ICU 72, app-local) | 72.1.0.3 | Unicode License (ICU) | `libicuuc/libicui18n/libicudata`; o texto da licença vai em `licenses/` e deve ser mantido |
| Silk.NET.Vulkan e dependências | 2.23.0 | MIT | bindings; o loader `libvulkan.so.1` e o driver são do sistema, não embutidos |
| MangoHud | 0.8.4 | MIT | bibliotecas 64 bits oficiais sem alteração em `components/mangohud/`; fonte: github.com/flightlessmango/MangoHud (v0.8.4) |
| OpenRGB | 1.1 | GPL-2.0-only | AppImage oficial sem alteração em `components/openrgb/`, executado como programa separado (sem ligação); fonte correspondente exata (commit 8e16de2) publicada em cada release do Ilmenyx como `OpenRGB-1.1-source.tar.gz` (`scripts/fetch-gpl-sources.sh`), além de codeberg.org/OpenRGB/OpenRGB (release_1.1); oferta escrita de 3 anos em `components/openrgb/SOURCE.txt`; texto da licença em `licenses/components/` |
| umu-launcher | 1.4.4 | GPL-3.0 | zipapp oficial sem alteração em `components/umu/` (github.com/Open-Wine-Components/umu-launcher, tag 1.4.4, commit cf3d1b1), executado com o python3 do sistema como programa separado; fonte correspondente publicada em cada release como `umu-launcher-1.4.4-source.tar.gz` (`scripts/fetch-gpl-sources.sh`); licenças em `licenses/components/umu-launcher/` |
| python-xlib (dentro do zipapp do umu-launcher) | 0.33 | LGPL-2.1-or-later | sem alteração; sdist oficial do PyPI publicado em cada release como `python-xlib-0.33.tar.gz` |
| truststore, urllib3, six (dentro do zipapp do umu-launcher) | 0.10.4, 2.7.0, 1.17.0 | MIT | sem alteração; licenças em `licenses/components/umu-launcher/` |

| Fonte Inter (via Avalonia.Fonts.Inter) | 4.x | SIL OFL 1.1 | Copyright (c) 2016 The Inter Project Authors; texto em `licenses/Inter-font-OFL-1.1.txt`; a fonte não é vendida separadamente |
| Material Design Icons (dados de caminho em `Icons.cs`) | @mdi/js 7.4.47 | Apache-2.0 | Pictogrammers; texto em `licenses/MaterialDesignIcons-Apache-2.0.txt` |
| Runtime .NET (embutido) | 10.0 | MIT + avisos de terceiros | `licenses/dotnet-runtime/LICENSE.TXT` e `THIRD-PARTY-NOTICES.TXT` do pacote de runtime |

Inventário, hashes e avisos coletados não equivalem a liberação jurídica de redistribuição.

## Pacote do Windows (0.37.0+, só Jogos)

`scripts/package-windows-x64.ps1` põe os avisos em `licenses-terceiros/` (no Windows, `licenses/` se misturaria com `LICENSES/`), com a lista exata
de pacotes e versões em `dependencias.tsv`. Não leva MangoHud, OpenRGB, umu-launcher, ICU nem Wine: usa o ICU do próprio Windows.

| Componente | Versão | Licença | Aviso em `licenses-terceiros/` |
|---|---|---|---|
| Runtime .NET (dentro do `.exe`) | 10.0.x | MIT + avisos de terceiros | `Microsoft.NETCore.App.Runtime.win-x64/` |
| Skia (`libSkiaSharp.dll`) e SkiaSharp | 3.119.4 | MIT; Skia BSD-3-Clause e avisos internos | `SkiaSharp/`, `SkiaSharp.NativeAssets.Win32/` |
| HarfBuzz (`libHarfBuzzSharp.dll`) e HarfBuzzSharp | 8.3.1.3 | MIT; HarfBuzz sob a licença "Old MIT" | `HarfBuzzSharp/`, `HarfBuzzSharp.NativeAssets.Win32/` |
| ANGLE (`av_libglesv2.dll`) | 2.1.27548.20260419 | BSD-3-Clause | `Avalonia.Angle.Windows.Natives/` |
| Avalonia e código de terceiros que ele incorpora | 12.1.4 | MIT, MS-PL, BSD-3-Clause e Apache-2.0 | `MIT-bibliotecas.txt`, `Avalonia-NOTICE.md` |
| MicroCom, NWayland, Silk.NET, Tmds.DBus | ver `dependencias.tsv` | MIT | `MIT-bibliotecas.txt` (o NWayland não publica linha de copyright) |
| Fonte Inter e Material Design Icons | como acima | SIL OFL 1.1 e Apache-2.0 | `Inter-font-OFL-1.1.txt`, `MaterialDesignIcons-Apache-2.0.txt` |

## Dados de compatibilidade de jogos (não acompanham o pacote; baixados pelo usuário)

- **ProtonDB** — relatos exportados em github.com/bdefore/protondb-data: Open Database License (ODbL) 1.0; conteúdo individual sob Database
  Contents License (DbCL) 1.0. O Ilmenyx monta um índice derivado só na máquina do usuário e mostra a atribuição na página. O índice não é redistribuído.
- **AreWeAntiCheatYet** — `games.json`, licença MIT (Copyright © 2021 Starz0r, Curve).
- **Steam Deck** — status de compatibilidade da loja Steam (Valve), consultado sob demanda. Steam e Steam Deck são marcas da Valve.
- **GOG (catálogo público)** — consulta por nome, sem login, só do recurso "controller_support" do produto com título igual (`catalog.gog.com/v1/catalog`), quando a loja da Steam não sabe; nada é guardado além do resultado (sim ou desconhecido) em cache local. GOG é marca de GOG sp. z o.o.; não há afiliação. Os termos de uso dessa API não foram lidos neste registro (PENDENTE DE REVISÃO).
- **PCGamingWiki** — não usada (API bloqueada para clientes que não são navegador); sem crédito necessário enquanto não for usada.
- **SteamDB** — não usado como fonte de dados (o FAQ do site proíbe scraping); apenas link.

## Wine e Proton para instaladores (não acompanham o pacote; baixados a pedido do usuário)

- **Soda 11.0-10** (projeto Bottles, github.com/bottlesdevs/wine, um build do Wine): LGPL-2.1-or-later. Baixado do lançamento oficial
  só quando o usuário escolhe o modo "Wine comum (Soda)" e confirma; conferido pelo SHA-256 fixado no código e guardado em
  `~/.local/share/ilmenyx/runners/wine-soda-11.0-10`. O Ilmenyx não redistribui o Wine; os fontes estão no repositório do projeto.
- **GE-Proton9-27** (github.com/GloriousEggroll/proton-ge-custom): licenças do Proton e dos seus componentes (BSD-3-Clause, LGPL e
  outras). Baixado do mesmo jeito para o modo "Proton clássico", conferido pelo SHA-512 fixado.

## Ícones da interface

- **Material Design Icons** (Pictogrammers, pacote `@mdi/js` 7.4.47): traçados SVG de cerca de 40 ícones copiados para
  `src/Ilmenyx.Desktop/Icons.cs`, sob a Apache License 2.0 (Pictogrammers Free License: ícones Apache-2.0, código MIT).

## Desenhos dos controles (página Controles)

Silhuetas vetoriais convertidas por `scripts/gen-controller-art.py` em dados de caminho C# (`src/Ilmenyx.Desktop/ControllerArt.*.cs`). **Modificadas**:
convertidas de SVG, recoloridas com a paleta do app, sem logotipos, textos e brilhos, com as partes ligadas ao estado do controle (e, em alguns casos,
formas acrescentadas: gatilhos, direcional do Xbox, barra de luz do DualShock 4, botão Guide do DualSense). Os SVG originais ficam em
`src/Ilmenyx.Desktop/Assets/Controllers/source/` (não entram no executável). Os textos das licenças estão em `LICENSES/`.

- **Xbox 360** (família Xbox): "Xbox360_gamepad.svg", Grumbel (Open Clip Art Library), Wikimedia Commons
  (https://commons.wikimedia.org/wiki/File:Xbox360_gamepad.svg). Licença: **CC0 1.0** (domínio público; `LICENSES/CC0-1.0.txt`).
- **DualShock 4**: "Dualshock 4 Layout", Tokyoship, Wikimedia Commons (https://commons.wikimedia.org/wiki/File:Dualshock_4_Layout.svg).
  Licença: **CC BY 3.0 Unported** (https://creativecommons.org/licenses/by/3.0/; `LICENSES/CC-BY-3.0.txt`). Créditos: "Tokyoship, Wikimedia Commons". Alterado, como descrito acima.
- **DualSense**: "PS5 DualSense Controller" (2024), Robin Christopher Ladiges (https://rcl.blackpinguin.de/). Licença: **CC BY-NC-SA 4.0**
  (https://creativecommons.org/licenses/by-nc-sa/4.0/; `LICENSES/CC-BY-NC-SA-4.0.txt`). Alterado, como descrito acima. Uso **não comercial** e
  compartilhamento pela mesma licença **só para esta adaptação** (`ControllerArt.DualSense.cs`); o restante do Ilmenyx mantém a sua licença. Se o Ilmenyx
  um dia permitir uso comercial desse arquivo, ele deve ser removido ou substituído.
- **Pro Controller (Nintendo)**: Imagem base gerada com IA pelo mantenedor e ajustada no GIMP (obra do mantenedor); ZL/ZR, GL/GR e ícone Home desenhados pelo mantenedor. Fonte: `ProController.svg`; gerado em `ControllerArt.ProController.cs`, sob PolyForm Noncommercial 1.0.0 com a titularidade do mantenedor.
- **Xbox One / Elite / Series (Microsoft)**: Imagem base gerada com IA pelo mantenedor, traçada e redesenhada (gatilhos, letras, botões Ver/Menu/Compartilhar e Guia sem logotipo) pelo mantenedor (obra do mantenedor). Fonte: `XboxSeries.svg`; gerado em `ControllerArt.XboxSeries.cs`, sob PolyForm Noncommercial 1.0.0 com a titularidade do mantenedor.
