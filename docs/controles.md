# Controles (gamepads): leitura, página e emulação como Xbox

Estado: IMPLEMENTADO e testado só com fixtures e fakes; NÃO TESTADO com controle real (ver CTRL-01, CTRL-02, CTRL-03 e CTRL-NAV-01 em `Sem_teste.md`).
A fase 1 só lê (sem captura exclusiva). A emulação (uinput + EVIOCGRAB) é da fase 3, mais abaixo, e só existe durante um jogo marcado.

No Windows a leitura é outra (XInput e HID), não há emulação de Xbox, e o controle como teclado e mouse usa `SendInput`: ver "Controles" em `docs/windows.md`. O resto deste documento descreve o Linux.

## O que é lido
- **Lista:** `/proc/bus/input/devices` (blocos I/N/P/U/H/B). Controle = tem `BTN_SOUTH` e `ABS_X` e um `eventN`. Os irmãos de sensor de
  movimento e touchpad do DualSense/DualShock 4 não têm `BTN_SOUTH` e não aparecem. Se existir `/run/udev/data/c13:<64+N>`, ele precisa ter
  `ID_INPUT_JOYSTICK=1`; sem esse arquivo vale só o bitmap.
- **Id estável:** `vid:pid:uniq` (MAC no Bluetooth) ou `vid:pid:phys` (USB); nunca o número do `eventN`.
- **Família:** por fabricante (045e Xbox, 054c PlayStation, 057e Nintendo, resto Genérico).
- **Entrada:** `/dev/input/eventN` aberto só para leitura; `struct input_event` de 24 bytes (64 bits); faixas por `EVIOCGABS`. Estado publicado a cada `SYN_REPORT`. Ao iniciar a leitura, `EVIOCGKEY` e `EVIOCGABS` dão o estado atual (botão segurado ou analógico fora do centro aparecem de imediato).
- **Mapeamento:** ABS_X/Y analógico esquerdo, ABS_RX/RY direito, ABS_Z/RZ gatilhos, ABS_HAT0X/Y direcional, `BTN_*` para nomes canônicos (no xpad, dos controles Xbox, 0x133 é o X, à esquerda, e 0x134 o Y, em cima: o inverso do hid-playstation, por isso a leitura troca os dois para a família Xbox)
  (South, East, West, North, L1, R1, L2, R2, L3, R3, Select, Start, Guide, DPad*). Vale também para o DualShock 4 (hid-sony desde o kernel 4.10 e
  hid-playstation). Reserva só para controles HID genéricos antigos sem ABS_RX/RY: ABS_Z/RZ vira o analógico direito e não há gatilho analógico. Y positivo = para baixo (convenção do evdev).
- **Bateria:** `/sys/class/power_supply/*` com `scope=Device` ligado ao controle (nome com o MAC ou ancestral comum do nó de evento). Ausente = nulo.
- **Luz:** LED multicolor `*:rgb:indicator*/multi_intensity` (DualSense). O DualShock 4 (`hid_playstation`) expõe a barra como três LEDs `input<N>:red`, `:green` e `:blue` (mais `:global`), em que `input<N>` é o dispositivo de entrada do próprio controle (a pasta acima do `eventX`); o app lê `brightness` / `max_brightness` de cada um, escala para 0..255 e só habilita os botões de cor se os três `brightness` forem graváveis pelo usuário. Num DS4 real (054c:09cc, kernel 7.3) os arquivos são do root (`rw-r--r--`): a cor aparece só para leitura. Visto por inspeção de leitura; ver CTRL-LED-01 em `Sem_teste.md`.
  Só escreve se o arquivo for gravável pelo usuário; sem sudo nem pkexec.
- **Vibração:** `EVIOCSFF` com `FF_RUMBLE` e evento `EV_FF`, máximo de 1000 ms, efeito removido no `finally`, só por chamada explícita.
  Layout de `ff_effect` de 48 bytes (64 bits).

## Matemática (`GamepadMath`, `DriftDetector`)
Normalização com zona plana do kernel, zona morta radial, circularidade (menor/maior máximo por ângulo em 32 faixas; faixa não visitada
conta 0) e deriva (repouso = nenhum botão; "Possível" na metade das amostras, "Deriva" em todas).
Um analógico segurado parece deriva: a interface deve pedir para soltar.

## Indisponível / limites
Sem EVIOCGKEY inicial (botões já pressionados ao abrir só aparecem no próximo evento). Receptor sem fio Xbox 360 (045e:0719) lista até 4
controles; só testado por fixture. Nintendo e controles genéricos usam o mapeamento padrão, sem validação.

## Segurança
Nenhum teste abre `/dev`. A leitura da página não usa grab nem uinput; só escreve em LED gravável e no efeito de vibração por pedido explícito. Grab e uinput só existem na emulação (fase 3).

## Página "Controles" (Desktop, fase 2)
`ControllersPage.cs`, no app completo (grupo JOGOS, chave `controllers`) e como aba da janela só de Jogos (depois de "Meu PC roda isso?").
Serviços injetáveis (`ControllersServices`: enumerar, ler, vibrar, bateria, luz); o smoke usa um falso, nunca abre `/dev/input`.

- **Pílulas** Testar · Emular · Vibração · Calibrar (a ativa em branco, setas esquerda/direita; um só Tab; anel de foco redondo, dentro da pílula).
- **Esquerda:** um cartão por controle (nome, USB/Bluetooth · família, bateria quando existe); o escolhido (ou com foco) ganha o anel branco. Setas cima/baixo.
- **Centro (Testar):** silhueta por modelo (`ControllerDrawing`, `ControllerArt`): Xbox (família) usa a do Xbox 360 (exceto os Microsoft One, Elite e Series, abaixo), DualSense (`054c:0ce6`, `0df2`) a do DualSense, e os demais PlayStation (`05c4`, `09cc`, `0ba0` e outros) a do DualShock 4; o Pro Controller da Nintendo (`057e:2009`) usa a silhueta do Pro Controller e o Switch 2 Pro Controller (`057e:2069`) a mesma com as aletas GL/GR (só nele; o pid 2069 vem da engenharia reversa da comunidade, não de `hid-ids.h` desta máquina, e as aletas não têm botão lido, só aparecem); os controles Microsoft Xbox One, Elite e Series (`045e:02d1`, `02dd`, `02e0`, `02e3`, `02ea`, `02fd`, `0b00`, `0b05`, `0b12`, `0b13`, `0b20`, `0b21`, `0b22`; o Adaptive `0b0a` não) usam a silhueta Xbox One/Series (`ControllerArt.XboxSeries`: guia como anel liso sem logotipo, letras A/B/X/Y neutras desenhadas como traço e escuras ao apertar, quatro direções do direcional acendendo separadas, gatilhos LT/RT enchendo de baixo para cima pelo valor analógico, contorno sempre visível e botões Ver/Menu/Compartilhar); o Compartilhar do Series é só desenhado: o `xpad` o envia como `KEY_RECORD`, que o app ainda não lê, então não acende (CTRL-XS-01); os demais Nintendo (Joy-Con etc.) e controles genéricos ficam com o desenho vetorial genérico (letras A B X Y; Nintendo na posição física).
  Xbox (silhueta e genérico) e Pro Controller mostram as letras A (baixo), B (direita), X (esquerda) e Y (cima), em cinza claro `#c9cfdd` e escuras (`#141821`) quando o botão está pressionado; o Pro desenha as letras como caminhos, o Xbox as escreve como texto sobre o botão. No Pro os gatilhos ZL/ZR são digitais e enchem por inteiro ao apertar. Mapa evdev do `hid-nintendo`: `BTN_SOUTH` = B (baixo), `BTN_EAST` = A (direita), `BTN_WEST` = Y (esquerda) e `BTN_NORTH` = X (cima), igual ao mapa do app (`GamepadView.FaceLabel`). PlayStation usa ✕ ○ □ △ como formas do próprio desenho. Botões, direcional, bumpers, Select/Start/Guide e L3/R3 acendem; gatilhos enchem de baixo para cima pelo valor; a tampa do analógico acompanha o eixo dentro do encaixe. No DualShock 4 e no DualSense a barra de luz mostra a cor real do controle (`GamepadLight`), cinza quando não há leitura (ou preto). A lógica (`GamepadView.Lit`, `Trigger`, `FaceLabel`, `DriftText`, `ArtFor`, `RequiredParts`) fica em `Ilmenyx.Core` e é testada; o desenho só pinta.
- **Direita:** barras de L2/R2, bateria (anel) com estado, luz (cor atual; botões de cor só se o arquivo for gravável) e **Vibrar** (400 ms, só no clique, motor escolhido em Vibração).
- **Calibrar:** círculo por analógico com ponto ao vivo e rastro das últimas 200 amostras, anel da zona morta (controle deslizante só visual, valor guardado na página), circularidade (`GamepadMath.Circularity`) e veredito de deriva
  (`DriftDetector`, alimentado a ~60 Hz por 120 amostras, ~2 s): "Sem deriva", "Possível deriva…", "Deriva: o analógico não volta ao centro". Segurar o analógico parece deriva: a tela pede para soltar analógicos e botões.
- **Estados:** sem controle, mensagem amigável com dica de USB/Bluetooth; nó de evento que não abre, o motivo do sistema e a orientação (sem sudo: regras udev/`steam-devices` ou grupo `input`).
- **Ciclo de vida:** a leitura começa quando a página fica visível e para ao ocultar (inclusive um ancestral oculto, como na janela de Jogos), ao sair ou ao fechar a janela. A interface aplica o estado mais novo a ~60 Hz (timer de 16 ms).
  Hot-plug: nova enumeração a cada ~2 s enquanto visível (leitura de `/proc`), que também reinicia uma leitura encerrada. Janela minimizada para a leitura e retoma ao restaurar (observa `WindowState`; no Wayland o compositor não informa o estado minimizado, então lá só vale a regra de visibilidade).

## Emulação como Xbox por jogo (fase 3)
Decisão do mantenedor: a emulação roda **somente** enquanto um jogo aberto pelo Ilmenyx está em execução **e** somente para jogos marcados no perfil. Ao fechar o jogo ela para.
Nada é global e nada acontece ao abrir o app.

- **Perfil do jogo** (`GameProfile`): `EmulateAs` (`null` = original, `xbox360`, `xboxone`) e `ControllerDeadzone` (0 a 0,5, opcional). Perfis antigos sem os campos continuam válidos.
  Configurado no Hub do jogo, seção **Controle** ("Emular como" e zona morta); vale na próxima abertura do jogo.
- **Como funciona** (`UinputGamepad.cs`, `ControllerEmulation.cs`, Platform.Linux): para cada controle conectado que não seja Xbox, cria um controle virtual em `/dev/uinput`
  com o nome e o id USB do xpad real (Xbox 360: "Microsoft X-Box 360 pad" 045e:028e; Xbox Series: "Microsoft Xbox One Controller" 045e:02ea), faixas do xpad
  (analógicos −32768..32767, gatilhos 0..255 em ABS_Z/RZ, direcional ABS_HAT0X/Y −1..1) e `EV_FF`/`FF_RUMBLE`. O controle real recebe `EVIOCGRAB` (o jogo deixa de vê-lo
  pelo evdev). Os eventos reais passam pelo mapa canônico para os códigos do xpad (Cross→BTN_A 0x130, Circle→BTN_B 0x131, Square→BTN_X 0x133, Triangle→BTN_Y 0x134,
  L1/R1 0x136/0x137, Create/Options/PS 0x13a/0x13b/0x13c, L3/R3 0x13d/0x13e, gatilhos analógicos, direcional como hat) e pela zona morta radial do perfil.
- **Vibração:** os pedidos do jogo ao controle virtual (`UI_BEGIN_FF_UPLOAD`/`UI_END_FF_UPLOAD`, apagar efeito e reprodução `EV_FF`) vão ao controle real **pelo mesmo descritor do grab**
  (escritas por outro descritor são descartadas enquanto há grab). Duração limitada a 10 s (efeito sem fim também vira 10 s); efeitos são parados e apagados ao encerrar.
- **hidraw:** o grab do evdev não esconde o hidraw que SDL/Proton leem. O jogo aberto pelo Ilmenyx recebe no ambiente `SDL_GAMECONTROLLER_IGNORE_DEVICES=0xVVVV/0xPPPP,…`
  (os controles reais) e `SDL_JOYSTICK_HIDAPI=0` (`ControllerEmulationModel.Environment`, entregue por `GameProfile.SessionEnvironment`, que nunca é gravado).
  Vale para jogos que o Ilmenyx abre diretamente (nativos, Proton/umu, Wine). Jogo Flatpak ou aberto por atalho de loja (`xdg-open`) não herda o ambiente.
- **Limpeza:** tudo é liberado em `finally`: efeitos parados, `EVIOCGRAB` solto, `UI_DEV_DESTROY`, descritores fechados; também ao cancelar e quando o controle real é desconectado.
  O controle virtual some ao fechar o jogo.
- **Sem emulação (no-op com motivo):** controle que já é Xbox (vendor 045e) só passa pelo controle virtual quando o perfil tem remapeamento, zona morta ou curva (veja "Correções por jogo"); sem controle conectado; sem permissão no `/dev/uinput`; falha ao criar (o jogo abre normalmente com o controle original, e a linha de status diz o motivo).
- **Jogos da Steam:** o ambiente deles não passa pelo Ilmenyx, então a emulação não vale; o Hub e a aba mostram "Na Steam, use o Steam Input".
- **Permissão no `/dev/uinput`:** sem sudo no Ilmenyx. A aba **Emular** mostra "Liberada" ou "Bloqueada" e, bloqueada, um comando para o usuário colar no Terminal (exibido, nunca executado):
  uma regra udev (`KERNEL=="uinput", SUBSYSTEM=="misc", OPTIONS+="static_node=uinput", TAG+="uaccess"`) que dá acesso ao usuário da sessão, a mesma ideia do pacote `steam-devices`,
  mais `modprobe uinput`. Instalar o `steam-devices` da distribuição também resolve. Depois pode ser preciso reconectar o controle ou reiniciar a sessão.
- **Aba Emular:** explica o recurso, mostra a permissão, se há emulação ativa agora e os jogos marcados (nome e modo); não há chave global.

### Estrutura de bytes e números usados (suposições conferidas contra os cabeçalhos do kernel)
`uinput_setup` 92 bytes (input_id 4×u16, nome[80], ff_effects_max u32); `uinput_abs_setup` 28 bytes (code u16 + 2 de preenchimento + input_absinfo 6×s32);
`uinput_ff_upload` 104 bytes (request_id, retval, effect 48, old 48); `uinput_ff_erase` 12 bytes; `input_event` 24 bytes (64 bits). Ioctls: `UI_DEV_SETUP` 0x405C5503, `UI_ABS_SETUP` 0x401C5504,
`UI_DEV_CREATE` 0x5501, `UI_DEV_DESTROY` 0x5502, `UI_SET_EVBIT/KEYBIT/ABSBIT/FFBIT` 0x40045564/65/67/6B, `UI_BEGIN/END_FF_UPLOAD` 0xC06855C8/0x406855C9, `UI_BEGIN/END_FF_ERASE` 0xC00C55CA/0x400C55CB,
`EVIOCGRAB` 0x40044590. Só 64 bits (como a vibração da fase 1). Os testes conferem os números e os layouts byte a byte, sem abrir dispositivo.

### Limites e o que não foi testado
Nenhum teste cria dispositivo virtual nem agarra controle real; o ciclo é testado com fakes (sem permissão, só Xbox, cancelamento, falha no meio). Com controle real: ver CTRL-03.
O mapa de botões assume controles que seguem a convenção de posição do kernel (DualShock 4, DualSense); Nintendo e genéricos não foram validados. Controle sem gatilho analógico usa L2/R2 como 0/1.
Zona morta e curva de resposta são aplicadas no controle virtual; a leitura da página Controles continua sem elas (a prévia em Calibrar é só visual). Remapeamento e curva com controle real: ver CTRL-04. Jogo com anti-cheat pode reagir a um controle virtual (não avaliado).

## Desenhos dos controles
As silhuetas vêm de três SVG de terceiros e de dois traçados do mantenedor (Pro Controller e Xbox One/Series), guardados em `src/Ilmenyx.Desktop/Assets/Controllers/source/` (só para rastreio; excluídos do executável) e convertidos por `scripts/gen-controller-art.py` (`python3 -I scripts/gen-controller-art.py [fontes] [saída] [pré-visualização]`, sem dependências; a pré-visualização gera um SVG recolorido por arte para conferir o mapeamento) nos arquivos `src/Ilmenyx.Desktop/ControllerArt.Xbox360.cs`, `ControllerArt.DualShock4.cs`, `ControllerArt.DualSense.cs` e `ControllerArt.ProController.cs` e `ControllerArt.XboxSeries.cs` (estes mantêm as próprias cores: cada forma leva o preenchimento e a cor acesa, `ArtStyle`). O gerador mantém ou descarta cada elemento por id (descarta logotipo PlayStation, o "X" verde do botão Guide do Xbox, textos START/BACK/dígitos, "L2/R2" e preenchimentos coloridos), dá a cada forma um papel (corpo, placa, botão, base do analógico, tampa, gatilho, barra de luz) e um nome de parte, e junta as transformações dos grupos em uma matriz por forma.

| Arte | Fonte | Autor | Licença |
|---|---|---|---|
| Xbox 360 | Wikimedia Commons, File:Xbox360_gamepad.svg | Grumbel (Open Clip Art Library) | CC0 1.0 |
| DualShock 4 | Wikimedia Commons, File:Dualshock_4_Layout.svg | Tokyoship | CC BY 3.0 (crédito "Tokyoship, Wikimedia Commons"; alterado) |
| DualSense | https://rcl.blackpinguin.de/, "PS5 DualSense Controller" | Robin Christopher Ladiges | CC BY-NC-SA 4.0 (alterado) |
| Pro Controller | `Assets/Controllers/source/ProController.svg` | mantenedor | PolyForm Noncommercial 1.0.0. Imagem base gerada com IA pelo mantenedor e ajustada no GIMP (obra do mantenedor); ZL/ZR, GL/GR e ícone Home desenhados pelo mantenedor. |
| Xbox One / Series | `Assets/Controllers/source/XboxSeries.svg` | mantenedor | PolyForm Noncommercial 1.0.0. Imagem base gerada com IA pelo mantenedor, traçada e redesenhada (gatilhos, letras, botões Ver/Menu/Compartilhar, Guia sem logotipo) pelo mantenedor. |

Alterações: conversão, recoloração com a paleta do app, remoção de marcas e textos; acrescentados por nós os gatilhos (DualShock 4 e Xbox 360), as quatro direções do direcional do Xbox, a barra de luz do DualShock 4 e o anel do botão Guide do DualSense. **CC BY-NC-SA 4.0 (DualSense):** só uso não comercial e a adaptação (`ControllerArt.DualSense.cs`) segue a mesma licença; o resto do Ilmenyx não é afetado, mas esse arquivo precisaria sair se o app fosse usado comercialmente. Textos das licenças em `LICENSES/` (obtidos do repositório oficial spdx/license-list-data); créditos também em THIRD-PARTY-NOTICES.md (aba Dependências do Sobre) e na Central de Ajuda.


## Correções por jogo: remapeamento, zona morta e curva (feat/controles)

Mesmo ciclo da emulação (só com o jogo aberto pelo Ilmenyx em execução, só jogos fora da Steam, liberado no `finally`). No perfil do jogo (`GameProfile`):
- `ButtonRemap`: botão canônico que age como outro (ex.: South↔East). Botões remapeáveis: A/B/X/Y, L1/R1, Select, Start, Guide, L3, R3; gatilhos e direcional são eixos no controle virtual e não mudam. Dois botões no mesmo destino viram um só.
- `ControllerDeadzone` (0..0,5) e `ResponseCurve` (`linear`, `suave` = m², `agressiva` = raiz de m): zona morta radial reescalada (alcance total preservado) e curva sobre a magnitude, nos dois analógicos (`GamepadMath.ApplyResponse`).
- Decisão: com "Original" e nenhuma correção, nada roda. Com alguma correção, controles Xbox também passam pelo controle virtual, com a mesma identidade (vid/pid/nome) do físico: um 360 continua 360. Controles não Xbox só passam com "Emular como". O ambiente que esconde o controle real do SDL não lista controles Xbox (o virtual tem os mesmos ids).
- Editor: Hub do jogo, seção Controle (Remapear botões com um menu por botão e atalhos Trocar A↔B, Trocar X↔Y, Restaurar; chips da curva). A aba Emular da página Controles lista os jogos marcados com o resumo das correções e remete à gaveta. Em Calibrar, a prévia mostra o ponto real (vazado) e o de saída (cheio) com a zona morta e a curva escolhidas, sem alterar nada.
- Selo na capa (vitrine e lista clássica): ícone de controle (silhueta sólida original do mantenedor, `Icons.GamepadSolid`, com cruz e três pontos vazados) no canto inferior direito quando há emulação/correção configurada (nunca em jogo da Steam). Sem fundo, funciona como liga/desliga: branco com ao menos um controle conectado, preto sem nenhum (um halo suave do tom oposto mantém a leitura sobre qualquer arte); uma sondagem a cada ~2 s, só com a biblioteca visível. Dica e nome acessível: "Controle configurado: ... (controle conectado)".
- Créditos: a imagem base do Pro Controller foi gerada com IA pelo mantenedor e ajustada no GIMP (obra do mantenedor). Os desenhos DS4, DualSense e Xbox 360 e o do Pro ganharam contorno externo contínuo para não sumirem no fundo.

## Taxa de leitura, touchpad, movimento, bateria e atalho (feat/controles)

Tudo só leitura (nenhum `grab`, nenhum `sudo`); o que depende de hardware real está em `Sem_teste.md` (CTRL-RATE-01, CTRL-TOUCH-01, CTRL-MOTION-01, CTRL-BAT-01, CTRL-KEY-01).
- **Taxa de leitura** (`ReportRateMeter`, Core): o `struct input_event` traz `timeval`; o acumulador guarda o tempo do `SYN_REPORT` em `GamepadState.TimeUs`. A janela deslizante guarda os últimos 256 intervalos; intervalos acima de 250 ms (controle ocioso, que só relata ao mudar) não contam. Mostra a mediana em Hz, a faixa (percentis 5 e 95 dos intervalos) e a oscilação (desvio padrão, ms), com USB ou Bluetooth. Aparece em Testar (sob o desenho) e em Calibrar; precisa de pelo menos 16 intervalos (mova um analógico).
- **Touchpad** (DS4/DualSense): o nó evdev irmão (nome terminando em `Touchpad`, com `ABS_MT_POSITION_X/Y`) continua fora da lista de cartões, mas `LinuxGamepads.Enumerate` o liga ao controle (`GamepadInfo.TouchpadPath`: mesmo vid/pid e mesmo `Uniq`, ou mesmo `Phys` sem `Uniq`). `TouchpadAccumulator` lê os dois primeiros slots multitoque (`ABS_MT_SLOT`, `ABS_MT_TRACKING_ID`, posição) e `BTN_LEFT` (clique). O desenho mostra até dois pontos e acende a área ao clicar; a área do touchpad em cada arte está em `ControllerArt.TouchRect`.
- **Movimento**: nó irmão `... Motion Sensors` (ou `(IMU)`, `hid-nintendo`) com `ABS_X/Y/Z` (acelerômetro) e `ABS_RX/RY/RZ` (giroscópio; graus/s = valor ÷ resolução do `absinfo`). `MotionFilter` (Core) é um filtro complementar (alfa 0,98): inclinação a partir da gravidade corrigindo o giro integrado. Convenção de eixos do `hid-playstation` (X direita, Y para cima, Z para o jogador): frente/trás = rotação em X (`atan2(-az, ay)`), lados = rotação em Z (`atan2(ax, ay)`), giro = velocidade em Y (sem referência, por isso só a velocidade). Zerar posição subtrai a posição atual. A aba só aparece quando o controle tem o nó; o desenho usa `Rotate3DTransform` (pitch em X, roll em Y). Os sinais por modelo não foram conferidos em hardware. Se todos os valores chegam exatamente em zero (o que um sensor bom nunca faz, pois sente a gravidade), a tela avisa "Este controle não envia dados de movimento".
- **Aviso de bateria** (`BatteryAlertTracker`, `ControllerBackground`): leitura do `power_supply` dos controles conectados a cada 60 s enquanto o app roda (janela ou bandeja). Limiares 15% e 5%, um aviso de cada por descarga; rearma ao carregar (`Charging`/`Full`) ou quando o nível passa de limiar+5. Com jogo aberto pelo Ilmenyx (`RunningGames.Any`): aviso sobre o jogo (`AchievementToast.TryShowBattery`, mesmo caminho dos avisos de conquista, só X11/XWayland) e, se não der para desenhar, notificação do sistema urgente; sem jogo: notificação do sistema. Opção em Controles ("Avisos e atalhos"), ligada por padrão (`ControllerBatteryAlerts`).
- **Atalho no controle** (`HotkeyDetector`, desligado por padrão, `ControllerHotkey`): "Botão central + Start" (Guide antes de Start) ou "Segurar o botão central por 3 s". Leitores evdev somente leitura nos controles conectados, só com a opção ligada. Dispara uma vez e só de novo depois de soltar o botão central; debounce de 2 s; ignorado com a página Controles aberta em Testar. Aceito: som curto (WAV sintetizado em `ConfirmSound`, gravado em `~/.local/share/ilmenyx/confirm.wav` e tocado com `pw-play`, `paplay` ou `canberra-gtk-play -f`; sem player, silêncio). Sem jogo aberto pelo Ilmenyx: traz o Ilmenyx para a frente; com jogo: "Fechar o jogo?" (diálogo no topo; A = botão de baixo confirma, B = o da direita cancela; teclado e mouse também) e confirmando usa o caminho normal de `GameCloser` (SIGTERM, espera, pergunta antes de forçar). No Windows, com um jogo aberto, o atalho abre o painel Pausa em vez dessa pergunta: ver [windows.md](windows.md).



## Layout, nomes, Desligar e correções de arte (2026-12-05, feat/controles)

- **Coluna esquerda**: os cartões dos controles e, logo abaixo, "Avisos e atalhos" (aviso de bateria e o atalho no controle). O atalho é uma pílula (`CtrlHotkeyPill`) que mostra a opção atual e abre um popover opaco (`BugButton.OpaquePopover`) com Desligado, Botão central + Start e Segurar o botão central por 3 s.
- **Renomear / Restaurar nome** (`ControllerNames`, Core): o nome vai em `IlmenyxSettings.ControllerNames`, pela chave estável `GamepadInfo.Id` (`vid:pid:uniq`, ou `vid:pid:phys` sem uniq). `LinuxGamepads.EnumerateNamed` aplica o nome onde os controles são listados (cartões, aviso de bateria, emulação); a página reaplica ao renomear, sem esperar a próxima leitura. Máx. 40 caracteres, sem caracteres de controle.
- **Desligar** (só Bluetooth, `BluetoothPads`): depois de uma confirmação roda `bluetoothctl disconnect <MAC>` como o usuário, pelo `BoundedProcess`/`HostSpawn` (no Flatpak, no host). O MAC vem do `uniq` e passa por regex estrita (`^([0-9A-F]{2}:){5}[0-9A-F]{2}$`); o texto da saída decide o sucesso, porque o `bluetoothctl` sai com 0 mesmo quando falha. Controles USB não mostram o botão.
- **Cartão duplicado**: `LinuxGamepads.Enumerate` junta nós com o mesmo (vid, pid, uniq) (uniq não vazio) num cartão só, o de menor número de `event`. Os dispositivos virtuais do próprio Ilmenyx (controle Xbox e teclado/mouse) recebem `phys = "ilmenyx-virtual"` (`UI_SET_PHYS`) e são ignorados na lista.
- **Analógicos**: o clique (L3/R3) reduz o topo a 0,9 e acende um anel branco em volta do poço, em todas as artes; mover só desloca o topo. DualShock 4 e DualSense desenham o topo menor (`ControllerArt.CapScale`: 0,56 e 0,85; o do DualShock 4 passou de 0,8 a 0,56 em 2026-12-06, 70% do tamanho anterior) e com curso maior (14 e 20 unidades da arte; Xbox Series 14), para o movimento aparecer.
- **Direcional do DualShock 4/DualSense**: o caminho `ABS_HAT0X/Y` -> `GamepadAccumulator` -> `GamepadView.Lit` -> partes `DPadUp/Down/Left/Right` da arte está coberto por teste (`ControllerArtTests.Hat_events_light_the_matching_dpad_part_of_the_art`); as quatro teclas ganharam contorno mais visível. A causa do direcional que não acendia no teste real de 2026-12-05 não foi encontrada só pelo código (ver `Sem_teste.md`, CTRL-DPAD-01).

## Navegação com o controle na janela de Jogos (2026-12-06, feat/controles)
- **Leitura:** a mesma de `ControllersServices` (evdev só leitura; nada é gravado, nada é capturado). O mapeamento puro está em `GamepadNavigator` (Core): direcional ou analógico esquerdo move (zona morta 0,55 com histerese em 0,35; segurar repete após 420 ms a cada 120 ms),
  Ⓐ (South) ativa, Ⓑ (East) volta, Ⓨ (North) restaura o ajuste em foco, Ⓧ (West) mostra a ajuda, LB/RB (L1/R1) trocam a aba do topo (no Hub, a seção do Hub). Com mais de um controle ligado, a barra de dicas mostra os botões do último usado. Ⓐ numa capa só a seleciona e leva o foco ao Jogar; Ⓑ no hero volta à capa. O roteamento está em `PadRouter` (Core). Botões só agem ao apertar; os que já estavam pressionados na primeira leitura e o Guide (segurado) são ignorados.
- **Quando vale:** só com a janela de Jogos ativa, em qualquer aba (ou com uma confirmação aberta), nenhum jogo aberto pelo Ilmenyx rodando e sem o atalho global em andamento (`ControllersPage.HotkeysSuppressed`). Com uma confirmação aberta, Ⓐ é Sim e Ⓑ é Não.
- **Testes:** `GamepadNavigationTests` (mapeamento, repetição, zona morta, botões já pressionados, Guide) e o smoke `GamesWindowAsync` com um controle falso (fluxo completo, inclusive LB/RB nas abas, a barra de dicas e o foco do controle); `GamepadNavigationTests` cobre BTN_TL/BTN_TR (0x136/0x137) do evdev de um DualShock 4 e de um Xbox 360 chegando ao navegador como L1/R1. **Causa do LB/RB "não chegar":** o evdev já entregava L1/R1; o navegador também. Fora do Hub a ação era um no-op (`HubCycleSection` ignora sem Hub) e a navegação só ficava ligada na aba Jogos. **NÃO TESTADO com controle físico** (CTRL-NAV-01 em `Sem_teste.md`).

## De onde vem "o jogo aceita controle" (2026-12-08)
O ícone de controle na capa, o filtro Controle e o cartão Controle da Visão geral usam, nesta ordem: a sua marca em "Este jogo aceita controle" (sempre vale), o `controller_support` da loja da Steam (só o AppID), o catálogo público da GOG (só o nome, título igual). Desconhecido em todas = não aceita. O balão do ícone e o cartão dizem a fonte: Segundo a loja da Steam, Segundo a GOG, Você marcou. A consulta é feita quando o jogo é adicionado, renomeado ou aparece pela primeira vez na biblioteca, em fila lenta, com cache de 30 dias (7 sem resposta) e disjuntor por fonte; nunca ao pintar a capa nem por temporizador. A PCGamingWiki não é usada (bloqueio Cloudflare; ver `Sem_teste.md`, CTRL-SRC-PCGW). Código: `ControllerCover`, `ControllerSupportFinder`, `CompatOnline`.
