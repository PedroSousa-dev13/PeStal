// WAV (RIFF, RIFX, RF64 and Sony Wave64), by dr_wav (deps/dr_libs; its implementation is built in DrWav.c)

#include <string>

#include "dr_wav.h"

#include "Formats.h"

namespace AudioDecode::Internal
{

namespace
{

// dr_wav's callbacks, on our File. With a tell callback dr_wav also cuts the length to what a truncated file holds.
size_t ReadCallback(void* source, void* buffer, size_t size)
{
	return static_cast<File*>(source)->Read(buffer, size);
}

drwav_bool32 SeekCallback(void* source, int offset, drwav_seek_origin origin)
{
	int whence = SEEK_SET;

	if (origin == DRWAV_SEEK_CUR)
		whence = SEEK_CUR;
	else if (origin == DRWAV_SEEK_END)
		whence = SEEK_END;

	return static_cast<File*>(source)->Seek(offset, whence) ? DRWAV_TRUE : DRWAV_FALSE;
}

drwav_bool32 TellCallback(void* source, drwav_int64* position)
{
	int64_t tell = static_cast<File*>(source)->Tell();

	if (tell < 0)
		return DRWAV_FALSE;

	*position = tell;

	return DRWAV_TRUE;
}

// The encodings dr_wav decodes; it opens others (MP3 or GSM in a WAV, for example) but reads nothing from them
bool IsDecodable(drwav_uint16 formatTag)
{
	switch (formatTag)
	{
		case DR_WAVE_FORMAT_PCM:
		case DR_WAVE_FORMAT_IEEE_FLOAT:
		case DR_WAVE_FORMAT_ALAW:
		case DR_WAVE_FORMAT_MULAW:
		case DR_WAVE_FORMAT_ADPCM:
		case DR_WAVE_FORMAT_DVI_ADPCM:
			return true;

		default:
			return false;
	}
}

struct WavDeleter
{
	void operator()(drwav* wav) const
	{
		drwav_uninit(wav);

		delete wav;
	}
};

using WavPtr = std::unique_ptr<drwav, WavDeleter>;

class WavDecoder : public Decoder
{
public:
	WavDecoder(std::unique_ptr<File> file, WavPtr wav, uint32_t sampleRate, size_t numChannels, uint64_t numFrames)
		: Decoder(Format::Wav, sampleRate, numChannels, numFrames), file(std::move(file)), wav(std::move(wav))
	{
	}

protected:
	size_t ReadFrames(std::span<float> output) override
	{
		size_t frames = output.size() / GetNumChannels();

		return (size_t)drwav_read_pcm_frames_f32(wav.get(), frames, output.data());
	}

	void SeekFrame(uint64_t frame) override
	{
		if (!drwav_seek_to_pcm_frame(wav.get(), frame))
			throw DecodeError("Can't seek in " + PathToUtf8(file->GetPath()));
	}

private:
	// Declared first, destroyed last: dr_wav reads it until drwav_uninit
	std::unique_ptr<File> file;
	WavPtr wav;
};

}

std::unique_ptr<Decoder> OpenWav(std::unique_ptr<File> file)
{
	std::string name = PathToUtf8(file->GetPath());

	auto opening = std::make_unique<drwav>();

	// On failure dr_wav has nothing to free
	if (!drwav_init(opening.get(), ReadCallback, SeekCallback, TellCallback, file.get(), nullptr))
		throw DecodeError("Can't open " + name + ": not a WAV file, or a damaged one");

	WavPtr wav(opening.release());

	if (!IsDecodable(wav->translatedFormatTag))
		throw DecodeError("Can't open " + name + ": unsupported WAV encoding (format " +
			std::to_string(wav->translatedFormatTag) + ")");

	if ((wav->channels < 1) || (wav->sampleRate < 1))
		throw DecodeError("Can't open " + name + ": bad WAV header");

	uint32_t sampleRate = wav->sampleRate;
	size_t numChannels = wav->channels;
	uint64_t numFrames = wav->totalPCMFrameCount;

	return std::make_unique<WavDecoder>(std::move(file), std::move(wav), sampleRate, numChannels, numFrames);
}

}
