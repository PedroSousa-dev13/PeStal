#pragma once

// WriteWav() saves 32-bit float samples, interleaved by frame as Decoder reads them, as a WAV file: 16 or 24-bit
// integer PCM, or 32-bit float. WavFileWriter writes one a block at a time, for audio that isn't in memory all at once.
//
// Integer formats scale by 2^15 or 2^23, round to the nearest step and clip to the format's range, so samples a Decoder
// read from a 16 or 24-bit WAV are written back exactly. NaN is written as 0. 32-bit float keeps the samples as they
// are, past +-1.0 too.
//
// The file is a plain RIFF WAV (a 16-byte "fmt " chunk and the "data" chunk, nothing else), so its audio is at most
// 4 GB. Channels are written in the order given; there's no channel mask.

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <memory>
#include <span>
#include <stdexcept>

#include "Decoder.h"

namespace AudioDecode
{

// A file that can't be written. what() names the file and says why.
class WriteError : public std::runtime_error
{
public:
	using std::runtime_error::runtime_error;
};

enum class WavSampleFormat
{
	Int16,
	Int24,
	Float32
};

// Writes samples (interleaved; a whole number of frames) to a new WAV file, replacing any file already there. Throws
// std::invalid_argument for a sample rate outside 1 to 384,000 Hz or a channel count outside 1 to 256 (what Decoder
// reads), or a sample count that isn't a multiple of numChannels; WriteError if the file can't be written or would be
// over 4 GB. A file that fails partway is deleted.
void WriteWav(const std::filesystem::path& path, std::span<const float> samples, uint32_t sampleRate,
	size_t numChannels, WavSampleFormat format);

// Writes a decoded file's audio
inline void WriteWav(const std::filesystem::path& path, const DecodedAudio& audio, WavSampleFormat format)
{
	WriteWav(path, audio.Samples, audio.SampleRate, audio.NumChannels, format);
}

// Writes a WAV file a block at a time: the same file WriteWav() writes, for audio that comes in pieces. The header is
// brought up to date after every Write(), so the file is a valid WAV of what's been written so far even if the program
// stops before Close(). That costs a few seeks per Write(): write blocks of thousands of frames, not a few at a time.
// Used from one thread at a time.
class WavFileWriter
{
public:
	// Creates the file, replacing any file already there. Throws std::invalid_argument for a sample rate or channel
	// count WriteWav() refuses, WriteError if the file can't be created.
	WavFileWriter(const std::filesystem::path& path, uint32_t sampleRate, size_t numChannels, WavSampleFormat format);

	// Closes the file as Close() does, if it wasn't closed, without throwing
	~WavFileWriter();

	WavFileWriter(const WavFileWriter&) = delete;
	WavFileWriter& operator=(const WavFileWriter&) = delete;

	// Appends samples (interleaved; a whole number of frames). Throws std::invalid_argument for a partial frame;
	// std::logic_error once closed. WriteError if they'd take the file over 4 GB: nothing is written, and the file so
	// far stays as it is, still open. WriteError if they can't be written: the file is deleted, and the writer closed.
	void Write(std::span<const float> samples);

	// Appends samples already in the file's format, written as they are: interleaved, little-endian 16 or 24-bit
	// signed integers (2 or 3 bytes each) or 32-bit floats. Throws as Write() does; std::invalid_argument for a byte
	// count that isn't a whole number of frames.
	void WriteRaw(std::span<const uint8_t> bytes);

	size_t GetNumChannels() const;

	// The frames written so far
	uint64_t GetNumFrames() const;

	// Finishes the file. Throws WriteError if anything written didn't reach it: the file is deleted. Once closed (or
	// after a failed Write()), it does nothing.
	void Close();

private:
	struct State;

	std::unique_ptr<State> state;
};

}
