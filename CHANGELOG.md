# Changelog

## 0.10.0 — por publicar

- **O teu som não se perde**: ao fechar, ou se a app cair, o PeStal guarda o som como o deixaste e reabre nele, na mesma página e com a mesma janela. EDITED ao lado do preset avisa que há alterações por guardar. Mudar de preset pergunta se as queres guardar.
- **Nada para deslizar**: as páginas, os pedais, a biblioteca de efeitos, a cadeia de sinal e o mapa MIDI mostram tudo de uma vez e crescem com a janela. Os controlos avançados dos pedais estão sempre no próprio pedal, e os 25 pedais da biblioteca aparecem todos. Só as listas dos teus ficheiros e presets ainda deslizam.
- **Microfones guardados nos presets**: a posição, o ângulo, a distância, o tipo e a mistura eram gravados mas nunca lidos de volta. Os presets antigos recuperam o que tinham. O mapa MIDI destes controlos também não voltava.
- **Microfones sem zumbido**: o simulador juntava 1 a 2% de ruído a qualquer nota, mesmo parado. Já não junta nada, e mover um microfone a tocar não faz estalidos.
- **Posição e distância mais reais**: a borda do cone escurece todos os agudos (antes só uma faixa perto dos 3,5 kHz) e aproximar o microfone levanta todos os graves. O segundo microfone começa como Ribbon.
- Mudar de captura ou de IR a tocar faz uma passagem curta, com muito menos estalo. Dry e Wet da coluna deslizam.
- Os presets já carregam com a interface de áudio desligada.
- Biblioteca: arrasta qualquer pedal para a cadeia, sem procurar a pega.

## 0.9.0 — 2026-12-30

- **Level dos drives**: no Screamer e no Distortion ia de −20 a 20 dB e quase todo o curso era alto demais. Agora é um volume de 0 a 10, como num pedal real: 0 é silêncio, 5 fica perto do nível da guitarra e 10 é um boost forte. O Level do Fuzz segue a mesma curva.
- **Drives mais limpos nas notas agudas**: Screamer, Distortion e Fuzz correm sempre a 4×, mesmo com o oversampling desligado, e deixam de juntar notas falsas. O atraso é de cerca de 0,1 ms.
- **Escalas de 0 a 10** onde havia unidades sem sentido num pedal: Echo Level do Delay (ia até 120%), Sensitivity e Resonance do AutoWah e Spread (antes Ratio) do Phaser e do Vibrato.
- **Gamas corrigidas**: o Tone do Screamer já não abafa o som no início do curso, os gates vão de −90 a 0 dB, o Makeup do Compressor tem 0 dB ao centro e os filtros do HighLow mostram Off quando não cortam.
- **Valores iniciais**: o Chorus abre a 0,8 Hz, porque a 2,5 Hz desafinava, e os reverbs abrem com 30% de Mix.
- Os presets guardados soam ao mesmo nível. Só mudam os que tinham o Level do Screamer acima de 6 dB, o do Distortion acima de 0 dB ou o Tone do Screamer abaixo de 400 Hz: ficam no novo limite.

## 0.8.1 — 2026-12-30

- **Tuner mais rápido**: 50 leituras por segundo em vez de 10, e a agulha segue a corda a cada imagem. Antes demorava mais de meio segundo a assentar.
- **Tuner mais certo**: uma corda grave podia aparecer até 10 cents acima do que era. O erro fica abaixo de 0,5 cents em notas de teste, e o oversampling 4× já não falha nas notas mais graves.
- O ruído com as cordas paradas já não mostra notas ao acaso, e a última nota fica esbatida um momento antes de desaparecer.
- **Nova página**: a nota cresce com a janela e tem setas de cada lado a indicar para onde afinar. Com uma afinação escolhida, há um botão por corda: acende a que estás a tocar, marca as já afinadas e, com um clique, fixa o tuner nela.

## 0.8.0 — 2026-12-30

- **Amp**: mais gain é sempre mais drive. As capturas só conhecem entradas até 0 dBFS; acima disso o amp ficava mais limpo ou saltava de nível.
- **Tempo**: BPM e TAP (tecla `T`) na barra de presets. Delay, Tremolo, Chorus, Flanger, Phaser e Vibrato podem seguir o tempo em figuras rítmicas (botão ♪ no knob). Presets e snapshots guardam a figura e o tempo.
- **Signal chain**: IN e OUT acompanham os blocos e têm medidores de nível com aviso de clipping. Os blocos estreitam antes de ser preciso deslizar e os amps em paralelo ficam alinhados.
- **Pedais**: Octave afinado nas notas graves, Tremolo com velocidade estável em sessões longas, oitava do Fuzz audível e sem offset, Shimmer mais afinado, Phaser e Vibrato sem acumular graves, novo Width no Flanger. Gamas e valores iniciais revistos em Compressor, gates, Screamer, Distortion, Delay, Chorus e Vibrato.
- Ligar e desligar um pedal faz um fade de 8 ms, sem estalo nem ecos antigos. Os VST3 alojados também recebem ordem para limpar os ecos.
- Editar a cadeia a tocar já não deixa passar a guitarra limpa nem bloqueia a app, e um valor inválido vindo do driver ou de um VST já não cala o rig.
- IN, OUT e tempo ficam iguais ao reabrir a app.
- Os snapshots guardam a captura pelo nome, e um preset com uma captura ou IR em falta diz qual é.
- Cada PR compila o motor, corre os testes e instala, abre e desinstala a app em Windows.

Falta a validação com guitarra e interface de áudio reais.

## 0.7.0 — 2026-12-27

- Capturas NAM/AIDA-X: identificação de Distortion, Fuzz, Overdrive, Reverb e das restantes famílias por metadados ou nome, com correção manual guardada.
- A aparência de uma captura não altera o processador, o modelo nem os parâmetros: um NAM continua a usar os controlos reais do NAM.
- Motor: ganho com rampa contínua, Fuzz com parâmetros suavizados e NAM/NAMMulti com um modelo fixo por callback. Elimina degraus de ganho, estalos ao rodar knobs e passagens limpas durante a troca de modelo.
- Leitura correta de unidades no Windows: Tone em 0–10, tempo, frequência, dB, %, rácio e oitavas; microfone em percentagem relativa e ângulo visual.
- **Nova interface Avalonia**: amp BE100 com grelha metálica e painel escovado; 25 pedais com corpo próprio, knobs, escala detalhada e footswitch funcional; biblioteca com miniaturas; cadeia de sinal com imagens dos pedais; Cabinet, afinador e diálogos reorganizados.
- O footswitch é o bypass real do plugin e a skin de uma captura continua a não alterar o processador nem os parâmetros.
- 69 testes Python, 30 verificações de perfis em C#, build Release sem erros e validação Avalonia offscreen em 980×560 e 1320×780 passam.

Inclui instalador Windows: `PeStal-Setup.exe`, `PeStal.msi` e `SHA256SUMS.txt`. A validação final com interface áudio e guitarra tem de ser feita em Windows.

## 0.6.0 — 2026-12-23

- 13 built-in pedals improved with 34 new parameters; all existing parameters and presets are preserved:
  - Reverb, Plate, Shimmer: Pre-Delay, Low Cut, High Cut; Spring adds Drip.
  - ConvoReverb: Pre-Delay, Decay, Tone, Low Cut, High Cut.
  - AutoWah: Sensitivity, Decay, Manual, Resonance, Reverse.
  - Fuzz: Tone; Compressor: Makeup Gain; Chorus: Mix, Tone; Flanger: Manual, Mix.
  - Delay: Modulation, Wow, Flutter; Octave: Octave Up; PitchShift: Mix.
- Pedal parameters now show real units (s, ms, Hz, dB, %).
- Older presets that lack the new parameters reset them to neutral values instead of inheriting the previous preset's settings.
- Native audit: 25 built-in pedals and 127 parameters with measurable audio changes; 327 UI/engine checks and 67 layout tests pass.

## 0.5.9 — 2026-12-22

- Parallel amps without a NAM capture are silenced in the engine: an empty amp no longer passes or amplifies the clean signal, and only amps with a loaded model take part in the mix. NAM pedals are not mistaken for amp models.

## 0.5.8 — 2026-12-22

- Tuner: the guitar stays audible while tuning; added a tuning selector (E Standard, Drop D, Eb Standard, Drop C#, D Standard, Drop C, Drop B, Drop A, Open G, Open D, DADGAD, …) showing the six string notes and up/down guidance.
- Oversampling changes no longer swap buffers while the engine is processing and transition smoothly between factors (crackling fix).
- Input menu renamed to match the real behaviour: "Input 1" (first input only) and "Mix 1+2" (both inputs mixed to mono).

## 0.5.7 — 2026-12-22

- The preset menu shows only user-saved presets: the Factory section, the 23 factory presets and the automatic Init preset are hidden (files are preserved). Search and the previous/next arrows only cycle user presets.

## 0.5.6 — 2026-12-22

- Removed the duplicate "Before the Amp" and "After the Cabinet" cards from the AMP page; pedals are placed and managed in the signal-chain dock.
- Fixed the stereo output channel copy in the audio client (the right channel was overwriting the processed left channel on stereo devices).
- Added a native audit that cycles through every addable built-in pedal, changes each rotary parameter, confirms the value reaches the engine and restores it.

## 0.5.5 — 2026-12-22

- Removed the Compare control; snapshots remain the way to store and preview settings.
- IN and OUT tiles now have level sliders with live readouts, wired to the engine's input gain and master output volume.
- Removed the duplicate PRE/POST lane strip; lane placement lives in the signal chain.

## 0.5.4 — 2026-12-21

- Dropping a `.zip` with several captures (for example a pedal capture pack) opens a chooser so one capture at a time is added to the rig.

## 0.5.3 — 2026-12-21

- New ram icon and app branding.
- Signal chain centred in the dock; "Expand to 3" moved next to "Add amp".
- Snapshot preview and store actions moved into a compact menu in the amp toolbar; removed the summary cards.

## 0.5.1 — 2026-12-21

- Cut/boost knobs (Gain, Bass, Middle, Treble, Presence, Master) draw their arc from 12 o'clock instead of from the minimum, so cuts grow left of zero and boosts grow right.

## 0.5.0 — 2026-12-21

- Amp lanes: per-amp `[NAM, AmpTone, Level, Cabinet]` chain, per-lane PRE/POST effects, shared POST chain.
- Reverb impulse-response import, Spring and Shimmer engines, Distortion and Octave pedals.
- 23 original factory presets; preset install-once and write-back guards.
- Fix: hidden knob/switch controls no longer write stale values back to the engine.

## 0.4.1 — 2026-12-21

- New `AmpTone` four-band tone stage after every NAM capture; six real amp knobs (Gain, Bass, Middle, Treble, Presence, Master).
- EQ-7 becomes a normal pedal; per-amp Gain/Master serialise under the owning amp instance.
- First MSI + Burn bundle installer.
