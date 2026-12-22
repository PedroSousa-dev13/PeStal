#include <algorithm>
#include <cstring>

#include "Decoder.h"
#include "Internal/File.h"
#include "Internal/Formats.h"

namespace AudioDecode
{

std::unique_ptr<Decoder> Decoder::Open(const std::filesystem::path& path)
{
	auto file = std::make_unique<Internal::File>(path);

	// The format from the first bytes
	char magic[4] = {};
	size_t magicSize = file->Read(magic, sizeof(magic));

	if (!file->Seek(0, SEEK_SET))
		throw DecodeError("Can't read " + Internal::PathToUtf8(path));

	if (magicSize == 4)
	{
		if (memcmp(magic, "OggS", 4) == 0)
			return Internal::OpenVorbis(std::move(file));

		// RIFF and RIFX (big-endian) WAV, RF64, and Wave64 (its GUID starts with "riff")
		if ((memcmp(magic, "RIFF", 4) == 0) || (memcmp(magic, "RIFX", 4) == 0) || (memcmp(magic, "RF64", 4) == 0) ||
			(memcmp(magic, "riff", 4) == 0))
			return Internal::OpenWav(std::move(file));

		// MP3: an ID3v2 tag, or a frame header (11 sync bits, then a layer: ADTS AAC has the same sync with layer 0)
		if ((memcmp(magic, "ID3", 3) == 0) ||
			(((uint8_t)magic[0] == 0xFF) && (((uint8_t)magic[1] & 0xE0) == 0xE0) && (((uint8_t)magic[1] & 0x06) != 0)))
			return Internal::OpenMp3(std::move(file));
	}

	throw DecodeError("Not a supported audio format: " + Internal::PathToUtf8(path));
}

Decoder::Decoder(Format format, uint32_t sampleRate, size_t numChannels, uint64_t numFrames)
	: format(format), sampleRate(sampleRate), numChannels(numChannels), numFrames(numFrames)
{
}

size_t Decoder::Read(std::span<float> output)
{
	// Never past the length, even if the codec would give more
	size_t frames = (size_t)std::min<uint64_t>(output.size() / numChannels, numFrames - position);
	size_t done = 0;

	while (done < frames)
	{
		size_t read = ReadFrames(output.subspan(done * numChannels, (frames - done) * numChannels));

		if (read == 0)
			break;

		done += read;
	}

	position += done;

	return done;
}

void Decoder::Seek(uint64_t frame)
{
	if (frame > numFrames)
		throw std::out_of_range("Seek past the end");

	SeekFrame(frame);

	position = frame;
}

DecodedAudio DecodeFile(const std::filesystem::path& path)
{
	std::unique_ptr<Decoder> decoder = Decoder::Open(path);

	DecodedAudio audio;

	audio.SampleRate = decoder->GetSampleRate();
	audio.NumChannels = decoder->GetNumChannels();
	audio.Samples.resize((size_t)decoder->GetNumFrames() * audio.NumChannels);

	size_t frames = decoder->Read(audio.Samples);

	// Only a file that ends early reads fewer
	audio.Samples.resize(frames * audio.NumChannels);

	return audio;
}

}
