#pragma once

// Decoder: reads an audio file as 32-bit float samples, interleaved by frame (for stereo: left, right, left, right ...).
//
// Decoder::Open() chooses the format from the file's first bytes (its name doesn't matter) and throws DecodeError if
// the file can't be decoded: missing, unreadable, not a supported format, or damaged. Supported: Ogg Vorbis; WAV
// (RIFF, RIFX, RF64 and Wave64 files: PCM of 1 to 64 bits, 32 and 64-bit float, A-law, mu-law, MS and IMA ADPCM); MP3
// (MPEG audio layers I to III, starting with an ID3v2 tag or a frame).
//
// MP3 is decoded by dr_mp3, as it does it: gapless (a LAME tag's encoder delay and padding are trimmed), with the
// length from the Xing tag if there is one. Opening an MP3 reads through its frame headers (no decoding) for a seek
// table. dr_mp3 can decode a frame less than the length says (it drops a last frame that anything follows), so an MP3
// can read a little short of GetNumFrames().
//
// The sample rate, channel count and length are known as soon as the file is open. Read() then gives the frames in
// order, and Seek() moves to any frame. DecodeFile() reads a whole file in one call.
//
// Samples aren't clipped: a loud lossy file decodes to peaks past +-1.0, as the codec gives them. Clip, or lower the
// gain, where that matters.
//
// Channels are in the file's own order. For more than two channels that order depends on the format (Vorbis: 3 is
// left, center, right; 5.1 is front left, center, front right, rear left, rear right, LFE. WAV: as stored, usually
// front left, front right, center, LFE, then the rest).
//
// A Decoder is used from one thread at a time.
//
// To save samples as a WAV file, see WavWriter.h.

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <memory>
#include <span>
#include <stdexcept>
#include <vector>

namespace AudioDecode
{

// A file that can't be decoded. what() names the file and says why.
class DecodeError : public std::runtime_error
{
public:
	using std::runtime_error::runtime_error;
};

enum class Format
{
	Vorbis,
	Wav,
	Mp3
};

class Decoder
{
public:
	// Opens a file and reads its header; throws DecodeError
	static std::unique_ptr<Decoder> Open(const std::filesystem::path& path);

	virtual ~Decoder() = default;

	Decoder(const Decoder&) = delete;
	Decoder& operator=(const Decoder&) = delete;

	Format GetFormat() const
	{
		return format;
	}

	uint32_t GetSampleRate() const
	{
		return sampleRate;
	}

	size_t GetNumChannels() const
	{
		return numChannels;
	}

	// The length, exact
	uint64_t GetNumFrames() const
	{
		return numFrames;
	}

	// The frame the next Read() starts at
	uint64_t GetPosition() const
	{
		return position;
	}

	// Reads up to output.size() / GetNumChannels() frames into output and returns how many it read: fewer only at the
	// end of the file, then 0. Throws DecodeError if the file turns out to be damaged.
	size_t Read(std::span<float> output);

	// Moves to a frame, 0 to GetNumFrames(); throws std::out_of_range beyond, DecodeError if the file is damaged
	void Seek(uint64_t frame);

protected:
	Decoder(Format format, uint32_t sampleRate, size_t numChannels, uint64_t numFrames);

	// Reads up to output.size() / GetNumChannels() frames, at least one unless the file has ended
	virtual size_t ReadFrames(std::span<float> output) = 0;

	virtual void SeekFrame(uint64_t frame) = 0;

private:
	Format format;
	uint32_t sampleRate;
	size_t numChannels;
	uint64_t numFrames;
	uint64_t position = 0;
};

// A whole file's audio
struct DecodedAudio
{
	uint32_t SampleRate = 0;
	size_t NumChannels = 0;
	std::vector<float> Samples;		// Interleaved

	size_t GetNumFrames() const
	{
		return (NumChannels == 0) ? 0 : (Samples.size() / NumChannels);
	}
};

// Decodes a whole file; throws DecodeError
DecodedAudio DecodeFile(const std::filesystem::path& path);

}
