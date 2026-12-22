# Changelog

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
