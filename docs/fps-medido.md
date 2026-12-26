# FPS medido na prática — metodologia e limites

O FPS mostrado na biblioteca (cartão **Desempenho medido**, em Jogos) vem da média do jogo executado neste PC, não de teste nem de
calibração. Código: `src/Ilmenyx.Core/FpsPractice.cs` (`MangoHudPlay`, `FpsHistory`), `src/Ilmenyx.Platform.Linux/MangoHudLogReader.cs`
(`ReadPlay`), `GameQualityDetector.cs` e `src/Ilmenyx.Desktop/LauncherPage.cs`.

No **Windows** os quadros vêm do próprio sistema (ETW), sem MangoHud, também em jogos da Steam e de outras lojas, e precisam de uma permissão dada uma vez: ver
[windows.md](windows.md#medição-de-fps). Os descartes, as janelas de 1 s, o 1% low e o mínimo de 60 s abaixo são os mesmos.

## Quando há medição (Linux)

Só em sessões abertas pelo Ilmenyx, em dois modos:

- **Medir FPS** (padrão, por jogo): com o MangoHud desmarcado, o lançador injeta o MangoHud com o overlay totalmente transparente (`alpha=0`, `background_alpha=0`; o `no_display=1` não grava log no MangoHud 0.8.4) e uma
  configuração própria só de log, `~/.config/ilmenyx/mangohud-medir.conf`; o seu `MangoHud.conf` nunca é lido nem alterado. Usa o MangoHud do
  sistema ou o do pacote (em jogo Flatpak, a extensão do runtime). Sem MangoHud o jogo abre normalmente e o Ilmenyx avisa que não mede.
  Desligue em jogos com anti-cheat ou incompatíveis com MangoHud. O lançamento guarda uma cópia do perfil: mudar opções com o jogo aberto
  só vale na próxima vez.
- **MangoHud** marcado: overlay visível, como antes (a medição vem do mesmo log).

Jogos da **Steam** e de lojas abertas por atalho não recebem injeção do Ilmenyx: ali só há medição com o MangoHud nas opções de
inicialização (na Steam, **Aplicar nas opções da Steam**). A pasta de logs mantém só os 30 CSV mais recentes. Ao fechar o jogo, o Ilmenyx lê os CSV da própria pasta de
logs (`~/.local/share/ilmenyx/mangohud`). Nada é medido sem o jogo aberto pelo Ilmenyx e nenhum número é inventado.

## Por que não é uma média simples

O log inclui launcher, menus e carregamentos, que têm FPS muito diferente do jogo. O cálculo:

1. **Log certo.** Os CSV começam pelo nome do processo (`nome_AAAA-MM-DD_...csv`). Entram só os que casam com o executável do jogo
   (sem extensão, com `.exe` do Wine ou cortado em 15 caracteres, comparação sem caixa e pontuação). Se nenhum casar, vale o de mais tempo válido.
   Logs de launcher e de `steamwebhelper` ficam de fora.
2. **Jogo de verdade.** Descartam-se os primeiros 20 s (carregamento, shaders) e os últimos 3 s. Quadros com frametime acima de 250 ms
   (carregamento) saem da média e são contados à parte (travadas).
3. **Janelas de 1 s.** FPS da janela = quadros / tempo da janela (quadros = FPS da amostra × intervalo entre amostras), não média
   de FPS por amostra.
4. **Resultado da sessão.** FPS típico = mediana das janelas; faixa = P10 a P90; 1% low = o pior 1 % das janelas de 1 s (P1). Antes era a
   média dos piores 1 % dos frametimes, mas o MangoHud registra um quadro por amostra de 100 ms e um único quadro de transição de sala
   (que ninguém sente) derrubava o valor para um dígito (Hollow Knight, 2026-11-23: 8 FPS sem engasgo perceptível). Vale com **60 s válidos** ou mais (`MangoHudPlay.MinValidSeconds`).
   `FpsSession.MinSeconds` (30 s) continua só para ler sessões antigas, que não aparecem mais no cartão (média simples sem segundos válidos).
   Uma sessão presa num limite comum (vsync, limitador) é marcada: o PC pode render mais.

Poucos segundos de menu a 500 FPS não mexem na mediana.

## Várias sessões

Por jogo: agrupa por **resolução + qualidade**; usa as últimas 10 sessões do grupo; FPS típico = mediana ponderada pelo tempo válido
das medianas das sessões: o valor em que se chega à metade do tempo jogado; quando o tempo abaixo dele já é 40–50 % do total (duas sessões de duração parecida, 63 e 102 FPS), a mediana é ambígua e os dois vizinhos entram na média ponderada pelo tempo (~83), em vez de ficar com o maior (idem para P10, P90 e 1% low). Mostra número de sessões e horas. Só entra a GPU atual (a da sessão mais
recente), então trocar de placa não mistura histórico.

## Qualidade usada no jogo (detecção)

Leitura somente, ao selecionar o jogo e ao fim da sessão, fora da interface, com prazo de 3 s e sem rede. Nada é escrito no jogo.

- **Unreal Engine:** `GameUserSettings.ini` em `<prefixo>/drive_c/users/*/AppData/Local/<Projeto>/Saved/Config/{Windows,WindowsNoEditor,WinGDK}/`
  (Proton) e `~/.config/Epic/<Projeto>/Saved/Config/Linux*/` (nativo). Projeto escolhido pelo nome parecido com o jogo ou o executável
  (ou o único existente). Lê `sg.*Quality` (0 Baixo, 1 Médio, 2 Alto, 3 e 4 Ultra): a moda com mais da metade dos valores vira o preset,
  senão "Personalizado". Lê também resolução e limite de FPS.
- **Unity:** empresa e produto de `<exe>_Data/app.info`; Proton: `user.reg` do prefixo (`UnityGraphicsQuality_h…`, `Screenmanager Resolution …`);
  nativo: `~/.config/unity3d/<Empresa>/<Produto>/prefs`. O nível Unity é um índice sem nome padrão: aparece como "nível N" e **não** vira preset;
  agrupa o histórico como "Unity nível N". A resolução é confiável.
- **Prefixo:** o escolhido no perfil, o do Ilmenyx para o `.exe` ou o `compatdata/<appid>` da Steam; cada um também com subpasta `pfx`.
- Outros motores: indisponível; use os botões de qualidade.

A escolha manual (botões do cartão **Qualidade no jogo**) prevalece sobre a detecção; "Automático" volta a usar a detectada. A
resolução do perfil, quando não for "Padrão", prevalece sobre a detectada.

## Limites conhecidos

- Os arquivos do motor podem estar defasados (jogo que não salvou ainda, ou que usa outro arquivo): a detecção é só uma pista.
- Frametime em amostras de 100 ms enxerga um quadro por amostra: por isso o 1% low usa janelas de 1 s; engasgos curtos dentro de um segundo
  ficam diluídos.
- Jogos que o MangoHud não consegue injetar (alguns Vulkan/anti-cheat) não geram log.
- Não testado com jogos reais ainda: `Sem_teste.md` (FPS-MEDIDO-01, QUALITY-DETECT-01).
