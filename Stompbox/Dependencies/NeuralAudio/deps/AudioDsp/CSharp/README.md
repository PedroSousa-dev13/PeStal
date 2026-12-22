# AudioDsp for C#

The C# wrapper for AudioDsp's C API (`../CAPI/AudioDspCAPI.h`). See the main README's "C#" section.

```csharp
using AudioDsp;

using var shifter = new PitchShifter<float>();

shifter.Init(48000);
shifter.SetSemitones(7);
shifter.Process(left, right, left, right);      // spans; in place is fine
```

- `T` is `float` or `double` (others throw `NotSupportedException`); each maps to the matching native instance.
- Errors from the native library arrive as `ArgumentException` (bad arguments) or `OutOfMemoryException`.
- `Process()`, `DetectPitch()`, `DetectPeaks()` and `Compute()` don't allocate.
- Classes so far: `PitchShifter<T>`, `TimeStretcher<T>`, `Resampler<T>` (with `ResamplerOptions`), `PitchDetector<T>` (with
  `PitchPeak<T>`), `MagnitudeSpectrum<T>`, `EnvelopeFollower<T>` (block calls only: one native call per sample would cost
  more than the work).
