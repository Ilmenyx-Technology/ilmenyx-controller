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

## Onde ficam os dados

Ajustes em `%APPDATA%\Ilmenyx\settings.json`; cache (capas, conquistas, índice do ProtonDB) em `%LOCALAPPDATA%\Ilmenyx\cache`.

## O que não existe no Windows

Proton, Wine e umu, MangoHud (e a medição de FPS por ele), GameMode, Flatpak, o instalador temporário de jogos, a emulação de
controle (Emular como) e o perfil de energia. Esses ajustes ficam escondidos ou sem efeito. O filtro "Linux" da biblioteca não aparece.

## Código

`src/Ilmenyx.Platform.Windows`: `WindowsGameLibrary`, `WindowsGameLauncher` e `WindowsSingleInstance` (mutex e pipe nomeado
`ilmenyx-controller`). O que é comum às plataformas fica no Core (`IGameLibrary`, `SteamLibraryFiles`, `IlmenyxPaths`).
