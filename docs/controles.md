# Controles (gamepads) — Fase 1: leitura e matemática

Estado: IMPLEMENTADO e testado só com fixtures; NÃO TESTADO com controle real (ver CTRL-01 e CTRL-02 em `Sem_teste.md`).
Esta fase não tem interface, emulação (uinput) nem captura exclusiva (EVIOCGRAB).

## O que é lido
- **Lista:** `/proc/bus/input/devices` (blocos I/N/P/U/H/B). Controle = tem `BTN_SOUTH` e `ABS_X` e um `eventN`. Os irmãos de sensor de
  movimento e touchpad do DualSense/DualShock 4 não têm `BTN_SOUTH` e não aparecem. Se existir `/run/udev/data/c13:<64+N>`, ele precisa ter
  `ID_INPUT_JOYSTICK=1`; sem esse arquivo vale só o bitmap.
- **Id estável:** `vid:pid:uniq` (MAC no Bluetooth) ou `vid:pid:phys` (USB); nunca o número do `eventN`.
- **Família:** por fabricante (045e Xbox, 054c PlayStation, 057e Nintendo, resto Genérico).
- **Entrada:** `/dev/input/eventN` aberto só para leitura; `struct input_event` de 24 bytes (64 bits); faixas por `EVIOCGABS`. Estado publicado a cada `SYN_REPORT`. Ao iniciar a leitura, `EVIOCGKEY` e `EVIOCGABS` dão o estado atual (botão segurado ou analógico fora do centro aparecem de imediato).
- **Mapeamento:** ABS_X/Y analógico esquerdo, ABS_RX/RY direito, ABS_Z/RZ gatilhos, ABS_HAT0X/Y direcional, `BTN_*` para nomes canônicos
  (South, East, West, North, L1, R1, L2, R2, L3, R3, Select, Start, Guide, DPad*). Vale também para o DualShock 4 (hid-sony desde o kernel 4.10 e
  hid-playstation). Reserva só para controles HID genéricos antigos sem ABS_RX/RY: ABS_Z/RZ vira o analógico direito e não há gatilho analógico. Y positivo = para baixo (convenção do evdev).
- **Bateria:** `/sys/class/power_supply/*` com `scope=Device` ligado ao controle (nome com o MAC ou ancestral comum do nó de evento). Ausente = nulo.
- **Luz:** LED multicolor `*:rgb:indicator*/multi_intensity` (DualSense). O DualShock 4 tem LEDs separados e fica sem luz por enquanto.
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
Nenhum teste abre `/dev`. Sem grab, sem uinput, sem escrita fora de LED gravável e do efeito de vibração por pedido explícito.

## Página "Controles" (Desktop, fase 2)
`ControllersPage.cs`, no app completo (grupo JOGOS, chave `controllers`) e como aba da janela só de Jogos (depois de "Meu PC roda isso?").
Serviços injetáveis (`ControllersServices`: enumerar, ler, vibrar, bateria, luz); o smoke usa um falso, nunca abre `/dev/input`.

- **Pílulas** Testar · Vibração · Calibrar (a ativa em branco, setas esquerda/direita; um só Tab). Emular entra na fase 3.
- **Esquerda:** um cartão por controle (nome, USB/Bluetooth · família, bateria quando existe); o escolhido (ou com foco) ganha o anel branco. Setas cima/baixo.
- **Centro (Testar):** desenho vetorial genérico, sem arte de marca. Xbox/Nintendo/genérico com letras (A B X Y; Nintendo na posição física), PlayStation com ✕ ○ □ △ desenhados como formas.
  Botões, direcional, bumpers, Select/Start/Guide e L3/R3 acendem; gatilhos enchem pelo valor; o ponto do analógico acompanha o eixo. A lógica (`GamepadView.Lit`, `Trigger`, `FaceLabel`, `DriftText`, `TrailBuffer`) fica no Core e tem testes.
- **Direita:** barras de L2/R2, bateria (anel) com estado, luz (cor atual; botões de cor só se o arquivo for gravável) e **Vibrar** (400 ms, só no clique, motor escolhido em Vibração).
- **Calibrar:** círculo por analógico com ponto ao vivo e rastro das últimas 200 amostras, anel da zona morta (controle deslizante só visual, valor guardado na página), circularidade (`GamepadMath.Circularity`) e veredito de deriva
  (`DriftDetector`, alimentado a ~60 Hz por 120 amostras, ~2 s): "Sem deriva", "Possível deriva…", "Deriva: o analógico não volta ao centro". Segurar o analógico parece deriva: a tela pede para soltar analógicos e botões.
- **Estados:** sem controle, mensagem amigável com dica de USB/Bluetooth; nó de evento que não abre, o motivo do sistema e a orientação (sem sudo: regras udev/`steam-devices` ou grupo `input`).
- **Ciclo de vida:** a leitura começa quando a página fica visível e para ao ocultar (inclusive um ancestral oculto, como na janela de Jogos), ao sair ou ao fechar a janela. A interface aplica o estado mais novo a ~60 Hz (timer de 16 ms).
  Hot-plug: nova enumeração a cada ~2 s enquanto visível (leitura de `/proc`), que também reinicia uma leitura encerrada. Janela minimizada continua lendo (não observamos o estado da janela).

