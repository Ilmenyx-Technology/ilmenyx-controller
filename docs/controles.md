# Controles (gamepads) — Fase 1: leitura e matemática

Estado: IMPLEMENTADO e testado só com fixtures; NÃO TESTADO com controle real (ver CTRL-01 e CTRL-02 em `Sem_teste.md`).
Esta fase não tem interface, emulação (uinput) nem captura exclusiva (EVIOCGRAB).

## O que é lido
- **Lista:** `/proc/bus/input/devices` (blocos I/N/P/U/H/B). Controle = tem `BTN_SOUTH` e `ABS_X` e um `eventN`. Os irmãos de sensor de
  movimento e touchpad do DualSense/DualShock 4 não têm `BTN_SOUTH` e não aparecem. Se existir `/run/udev/data/c13:<64+N>`, ele precisa ter
  `ID_INPUT_JOYSTICK=1`; sem esse arquivo vale só o bitmap.
- **Id estável:** `vid:pid:uniq` (MAC no Bluetooth) ou `vid:pid:phys` (USB); nunca o número do `eventN`.
- **Família:** por fabricante (045e Xbox, 054c PlayStation, 057e Nintendo, resto Genérico).
- **Entrada:** `/dev/input/eventN` aberto só para leitura; `struct input_event` de 24 bytes (64 bits); faixas por `EVIOCGABS`. Estado publicado a cada `SYN_REPORT`.
- **Mapeamento:** ABS_X/Y analógico esquerdo, ABS_RX/RY direito, ABS_Z/RZ gatilhos, ABS_HAT0X/Y direcional, `BTN_*` para nomes canônicos
  (South, East, West, North, L1, R1, L2, R2, L3, R3, Select, Start, Guide, DPad*). Exceção: DualShock 4 no hid-sony (054c:05c4, 09cc, 0ba0)
  usa ABS_Z/RZ para o analógico direito e ABS_RX/RY para os gatilhos. Y positivo = para baixo (convenção do evdev).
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
