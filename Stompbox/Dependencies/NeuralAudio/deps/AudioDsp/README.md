# AudioDsp

A library of C++20 DSP classes, including FFT, convolution, impulse response, resampling, and pitch detection/shifting.

## Conventions

- Audio classes are templates on the sample type, `float` or `double` (the `Sample` concept in `AudioDsp/Sample.h`),
  instantiated for both in the library. Their code stays in `.cpp` files.
- Multichannel audio is passed as `ChannelView<T>` (`AudioDsp/ChannelView.h`), a non-owning view of planar channel
  pointers and a frame count. Use `ChannelView<const T>` for input; a host's `float**` builds either directly. A
  single channel is a `std::span<T>`.
- Sizes and counts are `size_t`.
- Processing may be in place: every `Process(input, output)` accepts input and output as the same buffer (for
  multichannel, input channel *c* may be output channel *c*). Partially overlapping buffers are not supported. A class
  whose algorithm needs separate buffers makes its own scratch copy, so callers never have to. Hosts such as Stompbox
  process every plugin in place. Measured for `Convolver`: no cost (within 1% of separate buffers). For each new
  class, check what in-place costs and keep the cost negligible.
- Include headers with their folder: `#include "AudioDsp/PitchShifter.h"`.

## Classes

- **`AudioDsp::RealFFT<T>`** (`AudioDsp/RealFFT.h`): real FFT, `GetSize()` samples to `GetSize() / 2 + 1` complex bins and
  back (inverse unscaled; `GetInverseScale()`). Caller-owned buffers aligned to `SIMD_ALIGNMENT` (use `AlignedVector<T>`,
  `AudioDsp/AlignedVector.h`). Backed by pffft (deps/pffft), SIMD for float and double.
- **`AudioDsp::Convolver<T>`** (`AudioDsp/Convolution.h`): zero-latency convolution with an impulse response of any
  length (non-uniform partitioned), any host block size, in place allowed. `SetImpulse()` then `Process()`. The
  partition spectra are a `ConvolutionKernel<T>`, which channels can share and a loader thread can build.
  Long responses' later stages run on the audio thread in small steps by default; for long reverbs, especially on
  machines with weak cores, hand them to a background thread with
  `SetScheduler(AudioDsp::Worker::GetShared())`. Output is the same either way.
- **`AudioDsp::Resample<T>()`, `AudioDsp::Resampler<T>`, `AudioDsp::RateAdapter<T>`** (`AudioDsp/Resampler.h`): sample-rate
  conversion by polyphase windowed sinc, exact rational ratios. `Resample()` converts a whole signal (a file being
  loaded; linear phase, delay compensated). `Resampler` streams in real time (no allocation in `Process()`, a varying
  output count). `RateAdapter` runs a processor at another rate block for block, with a fixed latency (a model trained
  at 48 kHz in a 44.1 kHz host). Real-time use defaults to minimum phase: a 44.1 <-> 48 kHz round trip adds about
  0.2 ms (3 ms with linear phase).
- **`AudioDsp::Worker`**, **`AudioDsp::JobScheduler`** (`AudioDsp/Worker.h`, `AudioDsp/Job.h`): background work for real-time
  objects. A `Worker` is a thread; implement `JobScheduler` to run jobs your own way. A job the scheduler hasn't run in
  time is run by the audio thread, so a slow scheduler costs CPU, not audio.
- **`AudioDsp::EnvelopeFollower<T>`** (`AudioDsp/EnvelopeFollower.h`): one-pole level follower with attack and release
  times, on |x|, x squared or a level you supply; per sample or per block.
- **`AudioDsp::MagnitudeSpectrum<T>`** (`AudioDsp/MagnitudeSpectrum.h`): the magnitude spectrum of a block, Hann-windowed
  or not, bins DC through Nyquist.
- **`AudioDsp::PitchDetector<T>`** (`AudioDsp/PitchDetector.h`): monophonic pitch detection by FFT autocorrelation
  (from Bazz), with parabolic interpolation of the period. `DetectPeaks()` gives every candidate with its correlation
  and clarity, for callers that choose among them.
- **`AudioDsp::PitchShifter<T>`** (`AudioDsp/PitchShifter.h`): polyphonic pitch shifter, a correlation-spliced delay line
  with pick-attack re-sync. Mono or stereo, no allocation in `Process()`.
- **`AudioDsp::TimeStretcher<T>`** (`AudioDsp/TimeStretcher.h`): plays a recording held in memory (a song) at a speed, with a
  pitch shift, together or apart, in real time: the pitch shifter's engine with its write head moving through the
  source at the speed. Attacks are brought to land on time either way, and `GetPosition()` follows them.

## Building

The C++ library is a CMake project:

```
cmake -S . -B build
cmake --build build --config Release
```

To use it from another CMake project, add this repository (for example as a submodule) and link the `AudioDsp` target:

```
add_subdirectory(Dependencies/AudioDsp AudioDsp)
target_link_libraries(MyTarget PRIVATE AudioDsp)
```

Third-party code is copied into `deps/` (each folder's README says from where) and built into the library.

Built on its own, the project also builds the C API (`CAPI/AudioDspCAPI.h`, option `AUDIODSP_BUILD_CAPI`; off when another
project includes AudioDsp) as shared libraries in `build/bin/` (`build/bin/Release/` with Visual Studio): `audiodsp-capi`,
and on x64 a second build for CPUs with AVX2 and FMA, `audiodsp-capi-avx2`. They link the C++ runtime statically (the
static MSVC runtime on Windows, libstdc++ on Linux), so they need neither the Visual C++ redistributable nor a recent
libstdc++. On macOS they use the system's libc++ and run on macOS 11.0 or newer (`CMAKE_OSX_DEPLOYMENT_TARGET`, set when
AudioDsp is built on its own).

The C API libraries export the `audiodsp_` functions and nothing else, and AudioDsp's static libraries are built with hidden
symbols, so a plugin or library built with AudioDsp doesn't export it either. Code that exports more can clash with
another copy of AudioDsp (or pffft) loaded in the same process, as plugins in a DAW are. Keep it that way: name every C
API function `audiodsp_...` (on Linux, `CAPI/audiodsp-capi.map` exports exactly those; on macOS,
`CAPI/audiodsp-capi.exports`) and mark it `AUDIODSP_CAPI`. To check, `nm -D --defined-only libaudiodsp-capi.so` on Linux,
`nm -gU libaudiodsp-capi.dylib` on macOS or `dumpbin /exports audiodsp-capi.dll` on Windows lists only `audiodsp_`
functions.

## C#

The C# wrapper (`CSharp/AudioDsp`, .NET 10) wraps the C API. Its classes are generic on the sample type, as the C++ ones
are (`PitchShifter<float>`, `PitchDetector<double>`), and pass spans straight through without copying. At the first
call it loads `audiodsp-capi-avx2` if the CPU has AVX2 and FMA, `audiodsp-capi` otherwise (`AudioDspLibrary` says which; set
`AudioDspLibrary.ForceBaseline`, or the environment variable `AUDIODSP_FORCE_BASELINE=1`, to load the baseline build). The
two builds' results differ in the last bits (FMA rounds once).

From NuGet, reference the `AudioDsp` package: it carries the native libraries for Windows x64, Linux x64 and Linux arm64
(glibc 2.35 or newer) and macOS arm64 (11.0 or newer), and .NET picks the platform's. To build from source instead (a project reference to
`CSharp/AudioDsp/AudioDsp.csproj`), build the C++ project first: the C# project copies the native libraries from
`build/bin/` (or from `AudioDspNativeDir`).

AudioDsp has one version, `<Version>` in `CSharp/AudioDsp/AudioDsp.csproj`: the package's, and the one the C API
reports (`audiodsp_get_version`; CMake reads it from there).

## License

MIT (see LICENSE). Third-party notices are in THIRD-PARTY-NOTICES.txt.
