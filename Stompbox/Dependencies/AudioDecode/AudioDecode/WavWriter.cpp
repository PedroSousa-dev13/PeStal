// WriteWav() and WavFileWriter. dr_wav (deps/dr_libs) writes the header and keeps it up to date; the samples are
// converted here (dr_wav has no float to 24-bit conversion) and written as little-endian bytes.

#include <algorithm>
#include <bit>
#include <cmath>
#include <memory>
#include <string>
#include <system_error>
#include <vector>

#include "dr_wav.h"

#include "WavWriter.h"
#include "Internal/File.h"

namespace AudioDecode
{

namespace
{

using Internal::File;

size_t GetBytesPerSample(WavSampleFormat format)
{
	switch (format)
	{
		case WavSampleFormat::Int16:
			return 2;

		case WavSampleFormat::Int24:
			return 3;

		case WavSampleFormat::Float32:
			return 4;
	}

	throw std::invalid_argument("Unknown WAV sample format");
}

// A sample as a bits-bit integer: scaled by 2^(bits - 1) (the inverse of reading, so 16 and 24-bit samples come back
// exactly), rounded to the nearest, clipped
int32_t ToInt(float sample, int bits)
{
	if (std::isnan(sample))
		return 0;

	float scale = (float)(1 << (bits - 1));
	float scaled = sample * scale;

	if (scaled >= (scale - 1))
		return (int32_t)scale - 1;

	if (scaled <= -scale)
		return -(int32_t)scale;

	return (int32_t)std::lrint(scaled);
}

// Converts samples to the format's little-endian bytes in output
void Convert(std::span<const float> samples, WavSampleFormat format, uint8_t* output)
{
	switch (format)
	{
		case WavSampleFormat::Int16:
			for (float sample : samples)
			{
				int32_t value = ToInt(sample, 16);

				*output++ = (uint8_t)value;
				*output++ = (uint8_t)(value >> 8);
			}

			break;

		case WavSampleFormat::Int24:
			for (float sample : samples)
			{
				int32_t value = ToInt(sample, 24);

				*output++ = (uint8_t)value;
				*output++ = (uint8_t)(value >> 8);
				*output++ = (uint8_t)(value >> 16);
			}

			break;

		case WavSampleFormat::Float32:
			for (float sample : samples)
			{
				uint32_t value = std::bit_cast<uint32_t>(sample);

				*output++ = (uint8_t)value;
				*output++ = (uint8_t)(value >> 8);
				*output++ = (uint8_t)(value >> 16);
				*output++ = (uint8_t)(value >> 24);
			}

			break;
	}
}

void RemoveFile(const std::filesystem::path& path)
{
	std::error_code error;

	std::filesystem::remove(path, error);
}

// Only what Decoder reads (dr_wav's DRWAV_MAX_SAMPLE_RATE and DRWAV_MAX_CHANNELS, defined only in its implementation),
// so a file written can be read back. Within these the header's fields can't overflow.
void CheckFormat(uint32_t sampleRate, size_t numChannels)
{
	const uint32_t maxSampleRate = 384000;
	const size_t maxChannels = 256;

	if ((sampleRate == 0) || (sampleRate > maxSampleRate))
		throw std::invalid_argument("The sample rate must be 1 to " + std::to_string(maxSampleRate));

	if ((numChannels == 0) || (numChannels > maxChannels))
		throw std::invalid_argument("The channel count must be 1 to " + std::to_string(maxChannels));
}

// RIFF's chunk sizes are 32-bit, and the "RIFF" chunk holds 36 bytes of header besides the audio
const uint64_t maxDataBytes = 0xFFFFFFFF - 36;

std::string TooLarge(const std::string& name)
{
	return "Can't write " + name + ": over 4 GB of audio, too much for a WAV file";
}

}

struct WavFileWriter::State
{
	std::filesystem::path Path;
	std::string Name;
	WavSampleFormat Format = WavSampleFormat::Int16;
	size_t BytesPerSample = 0;
	size_t NumChannels = 0;
	uint64_t NumFrames = 0;

	std::unique_ptr<File> OutputFile;
	drwav Wav = {};
	bool SeekFailed = false;	// dr_wav ignores a failed seek when it updates the header

	std::vector<uint8_t> Buffer;

	// Throws unless the writer is open and the file has room for size more bytes
	void CheckWrite(uint64_t size)
	{
		if (!OutputFile)
			throw std::logic_error("The WAV file is closed");

		if (size > (maxDataBytes - Wav.dataChunkDataSize))
			throw WriteError(TooLarge(Name));
	}

	// Writes bytes in the file's format; if that fails, deletes the file, closes the writer and throws
	void WriteBytes(const uint8_t* data, size_t size)
	{
		bool ok = (drwav_write_raw(&Wav, size, data) == size);

		ok &= !SeekFailed;

		if (ok)
			return;

		drwav_uninit(&Wav);

		OutputFile.reset();

		RemoveFile(Path);

		throw WriteError("Can't write " + Name);
	}

	static size_t WriteCallback(void* target, const void* data, size_t size)
	{
		return static_cast<State*>(target)->OutputFile->Write(data, size);
	}

	static drwav_bool32 SeekCallback(void* target, int offset, drwav_seek_origin origin)
	{
		auto state = static_cast<State*>(target);

		int fileOrigin = (origin == DRWAV_SEEK_SET) ? SEEK_SET : ((origin == DRWAV_SEEK_CUR) ? SEEK_CUR : SEEK_END);

		bool ok = state->OutputFile->Seek(offset, fileOrigin);

		if (!ok)
			state->SeekFailed = true;

		return ok ? DRWAV_TRUE : DRWAV_FALSE;
	}
};

WavFileWriter::WavFileWriter(const std::filesystem::path& path, uint32_t sampleRate, size_t numChannels,
	WavSampleFormat format)
{
	size_t bytesPerSample = GetBytesPerSample(format);

	CheckFormat(sampleRate, numChannels);

	auto newState = std::make_unique<State>();

	newState->Path = path;
	newState->Name = Internal::PathToUtf8(path);
	newState->Format = format;
	newState->BytesPerSample = bytesPerSample;
	newState->NumChannels = numChannels;

	newState->OutputFile = std::make_unique<File>(path, Internal::FileMode::Write);

	drwav_data_format wavFormat = {};

	wavFormat.container = drwav_container_riff;
	wavFormat.format = (format == WavSampleFormat::Float32) ? DR_WAVE_FORMAT_IEEE_FLOAT : DR_WAVE_FORMAT_PCM;
	wavFormat.channels = (drwav_uint32)numChannels;
	wavFormat.sampleRate = sampleRate;
	wavFormat.bitsPerSample = (drwav_uint32)(bytesPerSample * 8);

	// Not sequential: dr_wav writes the header now, then seeks back to update its sizes after each write
	if (!drwav_init_write(&newState->Wav, &wavFormat, State::WriteCallback, State::SeekCallback, newState.get(),
		nullptr))
	{
		newState->OutputFile.reset();

		RemoveFile(path);

		throw WriteError("Can't write " + newState->Name);
	}

	state = std::move(newState);
}

WavFileWriter::~WavFileWriter()
{
	try
	{
		Close();
	}
	catch (...)
	{
	}
}

void WavFileWriter::Write(std::span<const float> samples)
{
	if ((samples.size() % state->NumChannels) != 0)
		throw std::invalid_argument("The sample count isn't a whole number of frames");

	state->CheckWrite((uint64_t)samples.size() * state->BytesPerSample);

	const size_t blockSamples = 16384;

	if (state->Buffer.empty() && !samples.empty())
		state->Buffer.resize(blockSamples * state->BytesPerSample);

	for (size_t start = 0; start < samples.size(); start += blockSamples)
	{
		std::span<const float> block = samples.subspan(start, std::min(blockSamples, samples.size() - start));

		Convert(block, state->Format, state->Buffer.data());

		state->WriteBytes(state->Buffer.data(), block.size() * state->BytesPerSample);
	}

	state->NumFrames += samples.size() / state->NumChannels;
}

void WavFileWriter::WriteRaw(std::span<const uint8_t> bytes)
{
	size_t frameBytes = state->BytesPerSample * state->NumChannels;

	if ((bytes.size() % frameBytes) != 0)
		throw std::invalid_argument("The byte count isn't a whole number of frames");

	state->CheckWrite(bytes.size());

	if (!bytes.empty())
		state->WriteBytes(bytes.data(), bytes.size());

	state->NumFrames += bytes.size() / frameBytes;
}

size_t WavFileWriter::GetNumChannels() const
{
	return state->NumChannels;
}

uint64_t WavFileWriter::GetNumFrames() const
{
	return state->NumFrames;
}

void WavFileWriter::Close()
{
	if (!state->OutputFile)
		return;

	// The header's sizes and the pad byte after audio of an odd size were written with the last block
	bool ok = (drwav_uninit(&state->Wav) == DRWAV_SUCCESS);

	ok &= !state->SeekFailed;
	ok &= state->OutputFile->Close();

	state->OutputFile.reset();

	if (!ok)
	{
		RemoveFile(state->Path);

		throw WriteError("Can't write " + state->Name);
	}
}

void WriteWav(const std::filesystem::path& path, std::span<const float> samples, uint32_t sampleRate,
	size_t numChannels, WavSampleFormat format)
{
	size_t bytesPerSample = GetBytesPerSample(format);

	CheckFormat(sampleRate, numChannels);

	if ((samples.size() % numChannels) != 0)
		throw std::invalid_argument("The sample count isn't a whole number of frames");

	// Before the file is made, so a file too large leaves nothing behind
	if (((uint64_t)samples.size() * bytesPerSample) > maxDataBytes)
		throw WriteError(TooLarge(Internal::PathToUtf8(path)));

	WavFileWriter writer(path, sampleRate, numChannels, format);

	writer.Write(samples);

	writer.Close();
}

}
