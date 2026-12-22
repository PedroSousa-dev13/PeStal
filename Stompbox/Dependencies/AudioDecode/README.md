# AudioDecode

A C++20 library for reading compressed and uncompressed audio files as float samples. Supported so far: Ogg Vorbis, WAV and MP3.
It also writes WAV files.

## Use

```cpp
#include "AudioDecode/Decoder.h"

// A whole file
AudioDecode::DecodedAudio audio = AudioDecode::DecodeFile("song.ogg");

// audio.SampleRate, audio.NumChannels, audio.Samples (interleaved)

// Or a block at a time
std::unique_ptr<AudioDecode::Decoder> decoder = AudioDecode::Decoder::Open("song.ogg");

std::vector<float> block(4096 * decoder->GetNumChannels());

while (size_t frames = decoder->Read(block))
{
	// frames frames of interleaved samples in block
}
```

- `Decoder::Open()` chooses the format from the file's first bytes, not its name. It reads the header, so the sample
  rate, channel count and exact length (`GetNumFrames()`) are known before decoding.
- `Read()` fills a buffer with interleaved 32-bit float frames; `Seek()` moves to any frame, exactly.
- Errors (a missing, unsupported or damaged file) throw `AudioDecode::DecodeError`, whose message names the file.
- Samples aren't clipped: a loud lossy file has peaks past +-1.0.
- Paths are `std::filesystem::path`, so Unicode file names work on Windows too.
- A damaged stretch in the middle of a file decodes as silence, so the audio after it stays in time and the file keeps
  its length.

## Formats

| Format | Codec |
|---|---|
| Ogg Vorbis (`.ogg`) | libvorbis 1.3.7 (vorbisfile), libogg 1.3.6 |
| WAV (`.wav`; RIFF, RIFX, RF64, Wave64): PCM 1 to 64 bit, float, A-law, mu-law, MS and IMA ADPCM | dr_wav 0.14.6 |
| MP3 (`.mp3`; MPEG audio layers I to III), gapless with a LAME tag | dr_mp3 0.7.4 |

## Writing WAV files

```cpp
#include "AudioDecode/WavWriter.h"

// Interleaved float samples, as Decoder reads them
AudioDecode::WriteWav("out.wav", samples, 48000, 2, AudioDecode::WavSampleFormat::Int24);

// Or a decoded file's audio
AudioDecode::WriteWav("out.wav", audio, AudioDecode::WavSampleFormat::Float32);

// Or a block at a time, for audio that isn't in memory all at once
AudioDecode::WavFileWriter writer("out.wav", 48000, 2, AudioDecode::WavSampleFormat::Int24);

writer.Write(block);	// As many times as needed
writer.Close();
```

- Formats: 16-bit and 24-bit integer PCM, 32-bit float.
- Integer formats round to the nearest step and clip to the format's range, so samples read from a 16 or 24-bit WAV are
  written back exactly. Float keeps samples as they are, peaks past +-1.0 too.
- A plain RIFF WAV: up to 4 GB of audio, 1 to 256 channels, no channel mask or other metadata.
- Errors (a file that can't be created or written, or audio over 4 GB) throw `AudioDecode::WriteError`, whose message
  names the file. A file that fails partway is deleted.
- `WavFileWriter` writes the same file as `WriteWav`, and keeps its header up to date after each `Write()`: the file is
  a valid WAV of what's been written so far even if the program stops before `Close()`. That takes a few seeks per
  `Write()`, so write blocks of thousands of frames. `WriteRaw()` takes samples already in the file's format
  (little-endian bytes), written as they are.

## Building

The C++ library is a CMake project:

```
cmake -S . -B build
cmake --build build --config Release
```

To use it from another CMake project, add this repository (for example as a submodule) and link the `AudioDecode`
target:

```
add_subdirectory(Dependencies/AudioDecode AudioDecode)
target_link_libraries(MyTarget PRIVATE AudioDecode)
```

The codecs are copied into `deps/` (each folder's README says from where) and built into the library. AudioDecode's
static library is built with hidden symbols, so a plugin or library built with it doesn't export the codecs, which
could clash with another copy loaded in the same process, as plugins in a DAW are.

## C#

The C# wrapper (`CSharp/AudioDecode`, .NET 10) wraps the C API:

```csharp
using AudioDecode;

using var decoder = new AudioDecoder("song.ogg");

// decoder.Format, decoder.SampleRate, decoder.Channels, decoder.NumFrames

float[] block = new float[4096 * decoder.Channels];

int frames;

while ((frames = decoder.Read(block)) > 0)
{
    // frames frames of interleaved samples in block
}
```

Errors throw `DecodeException` (an `IOException`), whose message names the file.

To write a WAV file:

```csharp
WavWriter.Write("out.wav", samples, 48000, 2, WavSampleFormat.Int24);

// Or a block at a time
using (var writer = new WavFileWriter("out.wav", 48000, 2, WavSampleFormat.Int24))
{
    writer.Write(block);
    writer.Close();
}
```

A file that can't be written throws an `IOException`.

From NuGet, reference the `AudioDecode` package: it carries the native library for Windows x64, Linux x64 and Linux
arm64 (glibc 2.35 or newer) and macOS arm64 (11.0 or newer), and .NET picks the platform's. To build from source
instead (a project reference to `CSharp/AudioDecode/AudioDecode.csproj`), build the C++ project first: the C# project
copies the native library from `build/bin/` (or from `AudioDecodeNativeDir`).

AudioDecode has one version, `<Version>` in `CSharp/AudioDecode/AudioDecode.csproj`: the package's, and the one the C
API reports (`audiodecode_get_version`; CMake reads it from there).

## License

MIT (see LICENSE). Third-party notices are in THIRD-PARTY-NOTICES.txt.
