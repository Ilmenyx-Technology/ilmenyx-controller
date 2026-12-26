# Ilmenyx Controller no Windows

No Windows o aplicativo se chama só **Ilmenyx Controller** e tem **uma única função: a seção de Jogos** (biblioteca, Conquistas, Diário,
"Meu PC roda isso?" e Controles). A versão completa, com diagnóstico, monitor, benchmarks e as
demais ferramentas, é exclusiva do Linux. No Windows o programa abre direto a janela de jogos, sem precisar de `--games`.

## Baixar e instalar

Windows 10 ou 11 de 64 bits. Não precisa instalar o .NET nem usar o administrador.

1. Na página de [releases](https://github.com/Ilmenyx-Technology/ilmenyx-controller/releases), baixe `Ilmenyx-Controller-<versão>-windows-x64.zip` da versão com "Windows" no
   nome (tag `windows-v...`).
2. Confira o arquivo no PowerShell e compare com o conteúdo do `.sha256`: `(Get-FileHash .\Ilmenyx-Controller-<versão>-windows-x64.zip -Algorithm SHA256).Hash.ToLower()`
3. Extraia a pasta `Ilmenyx Controller` inteira para onde quiser e abra `Ilmenyx Controller.exe`. As `.dll` precisam ficar ao lado dele.

O programa não tem assinatura digital, então o SmartScreen pode mostrar "O Windows protegeu o computador". Se o SHA-256 não for igual ao publicado, não abra.
Não é preciso desligar nenhuma proteção do Windows.

- **Atualizar:** não há atualização automática. Feche o Ilmenyx e troque a pasta pela nova; os dados continuam. Se a pasta mudar de lugar, crie os atalhos de novo.
- **Desinstalar:** se permitiu a medição de FPS, use antes **Desfazer a permissão…**. Depois feche o Ilmenyx e apague a pasta e os atalhos.
  Para apagar também os dados, apague `%APPDATA%\Ilmenyx` e `%LOCALAPPDATA%\Ilmenyx`.
- **Licenças e créditos:** em Gerenciar, na biblioteca, e nos arquivos da pasta do programa.

## O que a biblioteca encontra

Tudo é leitura: nada é instalado, alterado ou enviado.

| Origem | Como é detectada |
|---|---|
| Steam | Registro (`HKCU\Software\Valve\Steam` `SteamPath`, ou `HKLM\SOFTWARE\WOW6432Node\Valve\Steam` `InstallPath`), pastas de `steamapps\libraryfolders.vdf` e `appmanifest_*.acf` (mesmos leitores do Linux). Abre por `steam://rungameid/<id>`. |
| Epic Games | `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item`. Abre pelo `com.epicgames.launcher://apps/...` do iniciador. |
| GOG | `HKLM\SOFTWARE\WOW6432Node\GOG.com\Games\<id>` (nome, pasta e executável). |
| Riot | `%ProgramData%\Riot Games\RiotClientInstalls.json` e os `*.product_settings.yaml` de `Metadata`; só entram produtos com a pasta de instalação existente. Abre pelo `RiotClientServices.exe --launch-product=... --launch-patchline=...`. |
| Manual | Qualquer `.exe` adicionado pelo usuário, executado direto, na pasta dele e com os argumentos do perfil. |

Depois de abrir o jogo, o Ilmenyx espera o processo aparecer (até cerca de 90 s) e acompanha até ele fechar. Cancelar só para de
esperar; nunca fecha o jogo.

Um `.exe` marcado como "Executar como administrador" abre pela janela de permissão do próprio Windows, que só o usuário responde. O Ilmenyx acompanha esse jogo
normalmente. **Fechar jogo** pede para a janela fechar e só força o encerramento após confirmação; num jogo que roda como administrador o Windows não entrega esse pedido, então o app vai
direto para a pergunta de forçar.

Em jogos de Unity anterior a 2018 (ex.: Cuphead) só existe "tela cheia: sim ou não" (`Screenmanager Is Fullscreen mode*`): a opção sem borda liga a tela cheia, que com Direct3D 11 normalmente já é sem borda.

## O que os ajustes de cada jogo fazem no Windows

| Ajuste | Jogo manual e GOG (`.exe`) | Steam | Epic | Riot |
|---|---|---|---|---|
| Modo de janela, resolução, formato dos argumentos | Argumentos na abertura, no formato do motor (Unity/Unreal detectado; senão Source) | Só depois de **Aplicar na Steam** | Escondidos | Escondidos |
| Taxa de atualização | Só no formato Source (Unity e Unreal não têm argumento) | Idem, pelas opções da Steam | Escondida | Escondida |
| Argumentos extras | Fim da linha | Pelas opções da Steam | Escondidos (o atalho da loja não aceita) | Enviados ao cliente da Riot |
| Programas abertos com o jogo | Sim | Sim | Sim | Sim |
| Perfil de energia Alto desempenho | Sim | Sim | Sim | Sim |
| Medir FPS | Sim | Sim | Sim | Sim |
| Controle como teclado e mouse | Sim | Escondido (use o Steam Input) | Sim | Escondido (antitrapaça) |

- Com "Garantir avisos do Ilmenyx" ligado, o modo **Tela cheia** não é enviado: vale a tela cheia sem borda.
- **Opções da Steam:** o Ilmenyx grava no `localconfig.vdf` só os argumentos de janela, resolução, Hz e extras (nada de variáveis, MangoHud, GameMode ou Proton). Alguns jogos recebem os argumentos e os ignoram (o Celeste, por exemplo): nesses, a janela só muda no menu do próprio jogo.
  A Steam precisa estar fechada; com ela aberta, o app pergunta antes de fechá-la (`steam.exe -shutdown`) e guarda uma cópia do arquivo (`.ilmenyx.bak`).
- **Programas abertos com o jogo:** só `.exe`, abertos antes do jogo, na própria pasta. O caminho pode vir com ou sem aspas, seguido dos argumentos.
  Os marcados como "Fechar junto com o jogo" recebem o pedido de fechar e, após 1,5 s, são encerrados (um programa que roda como administrador pode continuar aberto).
  O Ilmenyx só fecha o que ele mesmo abriu.

- **Perfil de energia:** liga o plano Alto desempenho do Windows enquanto o jogo roda e devolve o anterior depois. Nos PCs sem esse plano (comum no Windows 10 e 11), usa o modo de energia
  "Melhor desempenho". Se você trocar o plano durante o jogo, a sua escolha fica. Se o Ilmenyx for encerrado à força, o plano volta na próxima abertura.
  Num notebook que troca entre tomada e bateria durante o jogo, o modo pode ficar no da fonte anterior.
- **Controle como teclado e mouse** (`WindowsKeyboardMouse`, `SendInput` com scan codes, sem driver): só age com um programa da pasta do jogo em primeiro plano e solta tudo ao sair dele.
  O jogo continua vendo o controle original (escondê-lo exige driver), então um jogo que já aceita controle pode receber o comando em dobro. Não chega a jogos abertos como administrador.
  Fica escondido nos jogos da Riot; não use em outros jogos com antitrapaça.
- **Componente que falta** (`MissingRuntimes`): antes de abrir um jogo com executável conhecido, o Ilmenyx lê quais DLLs do Visual C++ (2010 a 2022) e do DirectX de junho de 2010 ele importa.
  Se alguma não estiver no PC, avisa e oferece a página oficial da Microsoft ou abrir assim mesmo. Nada é baixado nem instalado pelo app. DLLs carregadas de outra forma pelo jogo não são percebidas.

## Medição de FPS

O cartão Desempenho medido e as regras do número são os do Linux ([fps-medido.md](fps-medido.md)); muda só de onde vêm os quadros.

- **Como mede** (`WindowsFps`, `FrameCounter`): uma sessão ETW em tempo real, com nome fixo ("Ilmenyx Controller FPS"), escuta os eventos de apresentação do Windows só enquanto há jogo aberto pelo Ilmenyx.
  Nada é injetado, nenhum arquivo do jogo é tocado e nada é gravado em disco além do resumo da sessão. Se uma queda deixar a sessão aberta, a próxima medição encerra só a que tem esse nome.
- **Fontes:** DXGI (Direct3D 10 a 12), Direct3D 9 e, para OpenGL e Vulkan, o núcleo gráfico (`DxgKrnl`, evento 184). O mesmo quadro pode aparecer em mais de uma; por processo vale uma só, a primeira dessa ordem
  com pelo menos 10% dos quadros da mais movimentada. Apresentações de teste, encobertas ou com erro não contam. Entre os processos do jogo, vale o que mostrou mais quadros.
- **Perdas:** se o Windows descartar mais de 1% dos registros, a sessão não é guardada e o app diz por quê.
- **Permissão** (`WindowsFpsPermission`): o Windows só deixa ler esses eventos a administradores e ao grupo "Usuários de log de desempenho" (`S-1-5-32-559`). O botão **Permitir medição de FPS…**, em Desempenho > Medir FPS,
  explica e, com confirmação, roda um comando fixo pela janela de administrador do Windows (`Add-LocalGroupMember`, com o SID da própria conta). Vale depois de sair da conta e entrar de novo. **Desfazer a permissão…** faz o contrário.
  Sem a permissão, os jogos abrem igual, só não são medidos.
- **O que a permissão abre:** qualquer programa da conta passa a poder registrar a atividade de desempenho do sistema. A confirmação diz isso.
- **Limites:** a GPU mostrada é a placa principal do PC; resolução e qualidade vêm do perfil do Ilmenyx, não do jogo; quadros criados por geração de quadros podem ser contados. Fechar o Ilmenyx com o jogo aberto descarta a medição.
- **Antitrapaça:** a leitura é passiva e fora do jogo, mas não há declaração oficial da Riot, BattlEye ou Easy Anti-Cheat sobre esse tipo de medição. Quem preferir desliga Medir FPS no jogo.

## Onde ficam os dados

Ajustes em `%APPDATA%\Ilmenyx\settings.json`; diário de jogo em `%APPDATA%\Ilmenyx\play-diary.jsonl`; cache (capas, conquistas, índice do ProtonDB) em `%LOCALAPPDATA%\Ilmenyx\cache`.

## O que não existe no Windows

As abas "Jogo não abre?" e "Compatibilidade" (só conhecem Proton e Linux), Proton, Wine e umu, MangoHud (a medição de FPS usa o próprio Windows, acima; não há contador na tela), GameMode, Flatpak, o instalador temporário de jogos e a emulação de
controle (Emular como). Esses ajustes ficam escondidos ou sem efeito. O filtro "Linux" da biblioteca não aparece.

## Conquistas e avisos

- **Steam:** lê `<Steam>\appcache\stats\UserGameStatsSchema_<appid>.bin` e `UserGameStats_<conta>_<appid>.bin` (a pasta vem do registro).
- **Cópias com emulador**, rodando direto no Windows (sem prefixo): `%PUBLIC%\Documents\Steam\CODEX|RUNE\<appid>\achievements.ini`, `%APPDATA%\Steam\CODEX\<appid>\achievements.ini`,
  `%APPDATA%\Goldberg SteamEmu Saves\<appid>\achievements.json`, `%APPDATA%\GSE Saves\...` e `%APPDATA%\EMPRESS\<appid>\remote\<appid>\achievements.json`.
  Enquanto o jogo, aberto pelo Ilmenyx, roda, cada conquista nova vira um aviso; a correção automática do Goldberg (com Desfazer) também vale.
- **O aviso é do próprio Ilmenyx**, nunca o do Windows nem `notify-send`: janela sem borda, sem foco, fora do Alt+Tab, que deixa o clique passar (estilos `WS_EX_NOACTIVATE`,
  `TOOLWINDOW`, `TOPMOST`, `TRANSPARENT`, `LAYERED` e `SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE)`, em `WindowsOverlay`). O som é o tom curto do Ilmenyx, gerado na memória e tocado pelo `winmm`.
- **Limite:** um jogo em tela cheia **exclusiva** é dono da tela e nenhum aviso aparece por cima (nem o do Windows). Funciona sobre jogo em janela ou em tela cheia sem borda.
- **"Garantir avisos do Ilmenyx (tela cheia sem borda)"** (por jogo, desligado por padrão, só no Windows): antes de abrir o jogo, põe o modo de tela dele em tela cheia sem borda.
  Unity: valor `Screenmanager Fullscreen mode*` em `HKCU\Software\<empresa>\<produto>` (de `<Jogo>_Data\app.info`). Unreal: `FullscreenMode` e `LastConfirmedFullscreenMode` em
  `%LOCALAPPDATA%\<Projeto>\Saved\Config\Windows*\GameUserSettings.ini` (gravação atômica, cópia `.ilmenyx-bak`). Só muda valores que já existem (abra o jogo uma vez antes), nunca apaga chaves ou
  arquivos, guarda os valores antigos no perfil e desmarcar devolve tudo. Outros motores: o jogo mostra o aviso para escolher "Janela sem bordas" no menu de vídeo.
- "Jogo em execução" usa os processos do Windows (pasta de instalação ou do executável). Opções só do Linux (GameMode, MangoHud, Wayland, Proton, prefixo, GPU por variáveis,
  emulação de controle e "Instalar jogo de Windows") ficam escondidas. A capa personalizada (Capa, em Gerenciar) vale para todos os jogos, também no Windows.
- **Capa** tem uma imagem para a biblioteca (o quadrado) e outra para o banner, cada uma com prévia, arquivo, link e Restaurar; "Trocar imagem…" no menu da capa leva até lá.
  Sem imagem própria, o lado usa a arte padrão; sem arte padrão, a imagem escolhida para o outro. Capas escolhidas em versões anteriores continuam valendo para os dois.
  No modo sofá, a capa é a da biblioteca e o fundo é o do banner. No perfil: `CoverPath` (biblioteca) e `BannerPath` (nulo segue `CoverPath`; vazio é arte padrão).

## Controles

Página Controles, navegação da janela pelo controle, ícone na capa, aviso de bateria fraca e atalho no controle funcionam como no Linux, sem driver e sem administrador. Estado: Xbox 360 por cabo e
DualShock 4 por Bluetooth aprovados com controles reais (25/12/2026); os demais só em simulação. Detalhes em `Sem_teste.md` (WIN-PAD-01 a 03).

| Controle | Como é lido | Vibração | Bateria | Luz, touchpad e movimento |
|---|---|---|---|---|
| Xbox e compatíveis | XInput (`xinput1_4.dll`), consultado a cada 5 ms | Sim | Nível aproximado (~); nada no cabo | Não |
| DualShock 4, DualSense | HID, USB e Bluetooth | Sim | Em passos de 10% | Sim; o controle não informa a cor atual, só recebe |
| Switch Pro | HID, USB (com a troca inicial 80 02 / 80 04) e Bluetooth | Não | Nível aproximado (~), só no relatório completo | Não |
| Outros | HID, pela descrição do próprio controle | Não | Não | Não |

- A leitura é compartilhada e vale em segundo plano. O par HID de um controle XInput (`IG_` no caminho) não aparece duas vezes.
- Ler um PlayStation por Bluetooth o passa para o relatório completo (é assim que touchpad, movimento e bateria chegam). Ele fica nesse modo até desligar; um jogo antigo de DirectInput pode estranhar.
- **Limites:** nos controles genéricos a ordem dos botões é a mais comum (Sony/Logitech) e pode vir trocada; o centro dos analógicos do Switch Pro e a escala do movimento são os padrões, sem a calibração
  gravada no controle. O Windows pode impedir o atalho de trazer a janela para a frente de um jogo.
- Não há controle virtual no Windows: a aba Emular, os ajustes de controle por jogo e o Desligar por Bluetooth não aparecem.
- O número de série (no PlayStation, o endereço Bluetooth) vira um código resumido antes de chegar à interface e aos ajustes.

**Simulador** (`tools/Ilmenyx.PadSim`, fora do `.slnx`): abre a janela de jogos real com controles falsos que geram os bytes que um controle de verdade envia. Usa pasta temporária, sem rede, e não abre jogos.

```
dotnet build tools/Ilmenyx.PadSim -c Release
dotnet run --project tools/Ilmenyx.PadSim -c Release --no-build -- --pads ps4,xbox,switch,generic
dotnet run --project tools/Ilmenyx.PadSim -c Release --no-build -- --check
```

O primeiro comando aperta tudo em sequência na página Controles até a janela ser fechada; `--check` confere cada controle sozinho, em menos de um minuto, e sai com 0 ou 1.

## Gerar o pacote

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-windows-x64.ps1
```

Precisa do SDK do .NET 10 (no PATH ou em `%LOCALAPPDATA%\Microsoft\dotnet`). Baixa do NuGet só o runtime `win-x64` e o compilador ReadyToRun oficiais, compila numa pasta própria dentro de
`.artifacts` e deixa lá o `.zip` e o `.sha256`; recusa sobrescrever. A versão vem de `src/Directory.Build.props`.

- **Um `.exe` só**, com o .NET dentro, sem trimming, e as três bibliotecas nativas (Skia, HarfBuzz, ANGLE) ao lado: nada é extraído para `%TEMP%`.
- **ReadyToRun** ligado: em 26/12/2026, num i5-1135G7, a janela apareceu em cerca de 0,7 s contra 1,5 s sem ele, por 57 MB a mais no `.exe`.
- O `.exe` final é o `Ilmenyx.Desktop.exe` renomeado; o assembly por dentro mantém o nome. Janela sem console, ícone, manifesto e descrição só valem com `-r win-x64`.
- O script confere se faltam avisos de licença e recusa o pacote se achar o caminho do projeto ou do usuário dentro de algum arquivo.
- `packaging/windows/ilmenyx.ico` é gerado dos ícones aprovados por `scripts/gen-windows-icon.ps1`.
- **Testar sem tocar nos seus dados:** feche o Ilmenyx e abra o `.exe` com a variável `USERPROFILE` apontando para uma pasta de teste que já tenha `AppData\Roaming` e `AppData\Local`.
- **Release:** a tag é `windows-v<versão>`. O aviso de versão nova do Linux a ignora (`ReleaseCheck`). Publique sem marcar como "Latest", que deve continuar sendo a do Linux.

## Código

`src/Ilmenyx.Platform.Windows`: `WindowsGameLibrary`, `WindowsGameLauncher`, `WindowsFps`, `FrameCounter`, `WindowsFpsPermission`, `WindowsSingleInstance` (mutex e pipe nomeado
`ilmenyx-controller`) e os controles: `PadParsers` (bytes para estado, sem E/S), `WindowsGamepads` (lista, leitores, vibração) e `WindowsPadSource` (XInput e HID). O que é comum às plataformas fica no Core (`IGameLibrary`, `SteamLibraryFiles`, `IlmenyxPaths`).

## Atalhos e "Meu PC roda isso?"

- **Criar atalho** grava um `.lnk` na área de trabalho ou no Menu Iniciar do usuário, com o ícone do jogo. Apagar o arquivo remove o atalho.
- **Meu PC roda isso?** lê o processador (registro), a memória (API do sistema), a placa e a memória de vídeo (DXGI) e a versão do Windows, sem administrador.
  Em placa integrada, a memória de vídeo é estimada pela RAM. O que não pode ser lido fica indisponível.

## Modo sofá

Biblioteca em tela cheia para TV e controle (também no Linux): botão de TV na barra de cima ou F11. É uma camada da própria janela de jogos (`SofaView`, `GamesWindow.Sofa.cs`),
desenhada para 1080 de altura e escalada por inteiro.

- **Início:** arte, logotipo e dados do jogo escolhido, com as fileiras "Continuar jogando" e "Todos os jogos".
- **Biblioteca:** grade de capas com os filtros da biblioteca e busca com teclado na tela.
- **Coleções:** um cartão por coleção e, no começo, "O que jogar hoje?". A abre, B volta ao mesmo cartão.
- **Controle:** A joga, X detalhes, Y busca, LB/RB abas, B sai. **Teclado:** setas, Enter, Espaço, F3, PageUp/PageDown, Esc.
- **Detalhes** abre a página do jogo, ampliada; B volta. Com um jogo aberto, Jogar vira "Voltar ao jogo".

## Coleções

Também no Linux, na janela de jogos. Favoritos, Na fila e Terminados sempre existem e não mudam de nome; o usuário cria as outras (`GameCollections`, gravadas em `IlmenyxSettings.Collections`).

- **Pôr um jogo:** botão direito (ou tecla de menu) na capa; coração no destaque, para Favoritos; ou Configurações do jogo, Gerenciar, Coleções, que também cria, renomeia e exclui.
- **Regras:** um jogo pode estar em várias. Terminados tira de Na fila, e o contrário. Excluir a coleção não mexe nos jogos. O nome tem até 40 letras e não se repete.
- **Filtros:** aparece um para cada coleção com jogo visível, e "Não terminados" quando há algum terminado.
- **Limite:** digitar o nome pede teclado físico; o resto funciona pelo controle.

## O que jogar hoje?

Botão ao lado de Gerenciar e primeiro cartão de Coleções no modo sofá (`GamePicker`, `PickView`). Sorteia entre os jogos visíveis, sem Terminados e sem os já abertos: qualquer jogo, na fila, nunca joguei, ou comecei e parei (14 dias ou mais).
Não repete antes de passar por todos do grupo. Tempo e última vez contam só o que foi aberto pelo Ilmenyx. Não usa rede nem grava histórico.

## Diário

Aba depois de Conquistas, também no Linux, na janela de jogos (`PlayDiary`, `DiaryPage`): esta semana e as últimas 12, últimas sessões, jogos parados (a regra de "Comecei e parei" do sorteio) e resumo do ano.
A página do jogo mostra as 3 últimas sessões dele em Visão geral.

- **Arquivo:** `play-diary.jsonl`, ao lado do `settings.json`, uma linha JSON por sessão (`v`, `key`, `name`, `start` em UTC, `seconds`). Uma linha estragada ou de versão futura é ignorada na leitura e mantida no arquivo.
- **O que entra:** só jogos abertos e acompanhados pelo Ilmenyx, com 1 minuto ou mais. Fechar o Ilmenyx com o jogo aberto grava a sessão até aquele momento. O tempo antigo (`PlayedSeconds`) não tem data e não entra.
- **Contas:** a sessão que passa da meia-noite é dividida entre os dias no fuso do PC; a semana começa no dia definido no sistema. Entradas juntas da biblioteca contam como um jogo; um jogo removido fica com o nome guardado.
- **Apagar diário** pede confirmação e apaga o arquivo; o total de cada jogo continua.

## Painel Pausa (só Windows)

Com um jogo aberto pelo Ilmenyx, o atalho do controle abre um painel por cima dele (`GamePanelWindow`): sessão e tempo total, volume do Windows, conquistas, bateria do controle, modo sofá e Fechar jogo.

- **Atalho:** Botão central + Start, ligado para quem nunca escolheu. Configurações gravadas por versões anteriores dizem "off" e continuam desligadas; ligue em Controles, "Avisos e atalhos".
- É uma janela comum: nada é injetado e o jogo não é pausado nem suspenso, então ele pode reagir aos botões apertados no painel.
- Fecha sozinho quando o jogo fecha ou quando outra janela vem para a frente, e devolve o foco ao jogo.
- **Limites:** em tela cheia exclusiva o jogo pode cobrir o painel ou ser minimizado; com o jogo como administrador, o Windows pode negar o foco (o painel ainda responde ao controle).
