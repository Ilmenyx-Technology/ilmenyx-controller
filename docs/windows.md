# Ilmenyx Controller no Windows

No Windows o aplicativo se chama só **Ilmenyx Controller** e tem **uma única função: a seção de Jogos** (biblioteca, Conquistas,
Compatibilidade, "Meu PC roda isso?" e Controles). A versão completa, com diagnóstico, monitor, benchmarks e as
demais ferramentas, é exclusiva do Linux. No Windows o programa abre direto a janela de jogos, sem precisar de `--games`.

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

- Com "Garantir avisos do Ilmenyx" ligado, o modo **Tela cheia** não é enviado: vale a tela cheia sem borda.
- **Opções da Steam:** o Ilmenyx grava no `localconfig.vdf` só os argumentos de janela, resolução, Hz e extras (nada de variáveis, MangoHud, GameMode ou Proton). Alguns jogos recebem os argumentos e os ignoram (o Celeste, por exemplo): nesses, a janela só muda no menu do próprio jogo.
  A Steam precisa estar fechada; com ela aberta, o app pergunta antes de fechá-la (`steam.exe -shutdown`) e guarda uma cópia do arquivo (`.ilmenyx.bak`).
- **Programas abertos com o jogo:** só `.exe`, abertos antes do jogo, na própria pasta. O caminho pode vir com ou sem aspas, seguido dos argumentos.
  Os marcados como "Fechar junto com o jogo" recebem o pedido de fechar e, após 1,5 s, são encerrados (um programa que roda como administrador pode continuar aberto).
  O Ilmenyx só fecha o que ele mesmo abriu.

## Onde ficam os dados

Ajustes em `%APPDATA%\Ilmenyx\settings.json`; cache (capas, conquistas, índice do ProtonDB) em `%LOCALAPPDATA%\Ilmenyx\cache`.

## O que não existe no Windows

A aba "Jogo não abre?" (só conhece Proton e Linux), Proton, Wine e umu, MangoHud (e a medição de FPS por ele), GameMode, Flatpak, o instalador temporário de jogos, a emulação de
controle (Emular como) e o perfil de energia. Esses ajustes ficam escondidos ou sem efeito. O filtro "Linux" da biblioteca não aparece.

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
- "Jogo em execução" usa os processos do Windows (pasta de instalação ou do executável). Opções só do Linux (GameMode, MangoHud, Wayland, Proton, prefixo, perfil de energia, GPU por variáveis,
  emulação de controle e "Instalar jogo de Windows") ficam escondidas. A capa personalizada (Capa, em Gerenciar) vale para todos os jogos, também no Windows.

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

## Código

`src/Ilmenyx.Platform.Windows`: `WindowsGameLibrary`, `WindowsGameLauncher`, `WindowsSingleInstance` (mutex e pipe nomeado
`ilmenyx-controller`) e os controles: `PadParsers` (bytes para estado, sem E/S), `WindowsGamepads` (lista, leitores, vibração) e `WindowsPadSource` (XInput e HID). O que é comum às plataformas fica no Core (`IGameLibrary`, `SteamLibraryFiles`, `IlmenyxPaths`).
