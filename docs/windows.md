# Ilmenyx Controller no Windows

No Windows o aplicativo se chama só **Ilmenyx Controller** e tem **uma única função: a seção de Jogos** (biblioteca, Conquistas,
Compatibilidade, "Jogo não abre?", "Meu PC roda isso?" e Controles). A versão completa, com diagnóstico, monitor, benchmarks e as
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
- **Opções da Steam:** o Ilmenyx grava no `localconfig.vdf` só os argumentos de janela, resolução, Hz e extras (nada de variáveis, MangoHud, GameMode ou Proton).
  A Steam precisa estar fechada; com ela aberta, o app pergunta antes de fechá-la (`steam.exe -shutdown`) e guarda uma cópia do arquivo (`.ilmenyx.bak`).
- **Programas abertos com o jogo:** só `.exe`, abertos antes do jogo, na própria pasta. O caminho pode vir com ou sem aspas, seguido dos argumentos.
  Os marcados como "Fechar junto com o jogo" recebem o pedido de fechar e, após 1,5 s, são encerrados (um programa que roda como administrador pode continuar aberto).
  O Ilmenyx só fecha o que ele mesmo abriu.

## Onde ficam os dados

Ajustes em `%APPDATA%\Ilmenyx\settings.json`; cache (capas, conquistas, índice do ProtonDB) em `%LOCALAPPDATA%\Ilmenyx\cache`.

## O que não existe no Windows

Proton, Wine e umu, MangoHud (e a medição de FPS por ele), GameMode, Flatpak, o instalador temporário de jogos, a emulação de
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

## Código

`src/Ilmenyx.Platform.Windows`: `WindowsGameLibrary`, `WindowsGameLauncher` e `WindowsSingleInstance` (mutex e pipe nomeado
`ilmenyx-controller`). O que é comum às plataformas fica no Core (`IGameLibrary`, `SteamLibraryFiles`, `IlmenyxPaths`).
