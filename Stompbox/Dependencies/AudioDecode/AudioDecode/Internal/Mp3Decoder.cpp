// MP3 (MPEG-1, 2 and 2.5 audio, layers I to III), by dr_mp3 (deps/dr_libs; its implementation is built in DrMp3.c)
//
// dr_mp3 handles the format: ID3v2, ID3v1 and APE tags, the Xing/LAME tag (gapless: the encoder delay and padding are
// trimmed) and frame sync. The length is dr_mp3's: from the Xing tag if there is one, otherwise from reading through
// the frame headers. Seeks use a seek table dr_mp3 builds when the file is opened, so they decode from a nearby frame,
// not from the start.

#include <algorithm>
#include <string>
#include <vector>

#include "dr_mp3.h"

#include "Formats.h"

namespace AudioDecode::Internal
{

namespace
{

size_t ReadCallback(void* source, void* buffer, size_t size)
{
	return static_cast<File*>(source)->Read(buffer, size);
}

drmp3_bool32 SeekCallback(void* source, int offset, drmp3_seek_origin origin)
{
	int whence = SEEK_SET;

	if (origin == DRMP3_SEEK_CUR)
		whence = SEEK_CUR;
	else if (origin == DRMP3_SEEK_END)
		whence = SEEK_END;

	return static_cast<File*>(source)->Seek(offset, whence) ? DRMP3_TRUE : DRMP3_FALSE;
}

drmp3_bool32 TellCallback(void* source, drmp3_int64* position)
{
	int64_t tell = static_cast<File*>(source)->Tell();

	if (tell < 0)
		return DRMP3_FALSE;

	*position = tell;

	return DRMP3_TRUE;
}

// About one seek point per 16 KB of file: a second at 128 kbps
const uint64_t bytesPerSeekPoint = 16384;

struct Mp3Deleter
{
	void operator()(drmp3* mp3) const
	{
		drmp3_uninit(mp3);

		delete mp3;
	}
};

using Mp3Ptr = std::unique_ptr<drmp3, Mp3Deleter>;

class Mp3Decoder : public Decoder
{
public:
	Mp3Decoder(std::unique_ptr<File> file, Mp3Ptr mp3, std::vector<drmp3_seek_point> seekPoints, uint32_t sampleRate,
		size_t numChannels, uint64_t numFrames)
		: Decoder(Format::Mp3, sampleRate, numChannels, numFrames), file(std::move(file)), seekPoints(std::move(seekPoints)),
		mp3(std::move(mp3))
	{
	}

protected:
	size_t ReadFrames(std::span<float> output) override
	{
		size_t frames = output.size() / GetNumChannels();

		return (size_t)drmp3_read_pcm_frames_f32(mp3.get(), frames, output.data());
	}

	void SeekFrame(uint64_t frame) override
	{
		if (!drmp3_seek_to_pcm_frame(mp3.get(), frame))
			throw DecodeError("Can't seek in " + PathToUtf8(file->GetPath()));
	}

private:
	// Declared before mp3, destroyed after it: dr_mp3 uses them until drmp3_uninit
	std::unique_ptr<File> file;
	std::vector<drmp3_seek_point> seekPoints;
	Mp3Ptr mp3;
};

}

std::unique_ptr<Decoder> OpenMp3(std::unique_ptr<File> file)
{
	std::string name = PathToUtf8(file->GetPath());

	// The file's size, for the seek table's
	if (!file->Seek(0, SEEK_END))
		throw DecodeError("Can't read " + name);

	int64_t fileSize = file->Tell();

	if ((fileSize < 0) || !file->Seek(0, SEEK_SET))
		throw DecodeError("Can't read " + name);

	auto opening = std::make_unique<drmp3>();

	// On failure dr_mp3 has nothing to free
	if (!drmp3_init(opening.get(), ReadCallback, SeekCallback, TellCallback, nullptr, file.get(), nullptr))
		throw DecodeError("Can't open " + name + ": not an MP3 file, or a damaged one");

	Mp3Ptr mp3(opening.release());

	if ((mp3->channels < 1) || (mp3->sampleRate < 1))
		throw DecodeError("Can't open " + name + ": bad MP3 header");

	uint64_t numFrames = drmp3_get_pcm_frame_count(mp3.get());

	if (numFrames == 0)
		throw DecodeError("Can't open " + name + ": no MP3 audio");

	std::vector<drmp3_seek_point> seekPoints((size_t)std::min<uint64_t>(((uint64_t)fileSize / bytesPerSeekPoint) + 1,
		0xFFFFFFFF));
	drmp3_uint32 seekPointCount = (drmp3_uint32)seekPoints.size();

	if (!drmp3_calculate_seek_points(mp3.get(), &seekPointCount, seekPoints.data()))
		throw DecodeError("Can't read " + name);

	seekPoints.resize(seekPointCount);

	if (!drmp3_bind_seek_table(mp3.get(), seekPointCount, seekPoints.data()))
		throw DecodeError("Can't read " + name);

	uint32_t sampleRate = mp3->sampleRate;
	size_t numChannels = mp3->channels;

	return std::make_unique<Mp3Decoder>(std::move(file), std::move(mp3), std::move(seekPoints), sampleRate, numChannels,
		numFrames);
}

}
