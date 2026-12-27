# Changelog

## 0.7.0 — 2026-12-27 · pré-visualização de código

- Capturas NAM/AIDA-X: identificação de Distortion, Fuzz, Overdrive, Reverb e das restantes famílias por metadados ou nome, com correção manual guardada.
- A aparência de uma captura não altera o processador, o modelo nem os parâmetros: um NAM continua a usar os controlos reais do NAM.
- Motor: ganho com rampa contínua, Fuzz com parâmetros suavizados e NAM/NAMMulti com um modelo fixo por callback. Elimina degraus de ganho, estalos ao rodar knobs e passagens limpas durante a troca de modelo.
- Leitura correta de unidades no Windows: Tone em 0–10, tempo, frequência, dB, %, rácio e oitavas; microfone em percentagem relativa e ângulo visual.
- **Nova interface Avalonia**: amp BE100 com grelha metálica e painel escovado; 25 pedais com corpo próprio, knobs, escala detalhada e footswitch funcional; biblioteca com miniaturas; cadeia de sinal com imagens dos pedais; Cabinet, afinador e diálogos reorganizados.
- O footswitch é o bypass real do plugin e a skin de uma captura continua a não alterar o processador nem os parâmetros.
- 69 testes Python, 30 verificações de perfis em C#, build Release sem erros e validação Avalonia offscreen em 980×560 e 1320×780 passam.

**Esta versão não inclui instalador Windows.** A release estável com `PeStal-Setup.exe` e `PeStal.msi` continua a ser a v0.6.0. Esta é uma pré-visualização de código e não inclui maquete web nem instalador; a validação final com interface áudio e guitarra tem de ser feita em Windows.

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
