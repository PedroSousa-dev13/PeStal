// Ogg Vorbis, by libvorbis's vorbisfile (deps/libvorbis)

#include <algorithm>
#include <climits>
#include <string>

#include <vorbis/vorbisfile.h>

#include "Formats.h"

namespace AudioDecode::Internal
{

namespace
{

// vorbisfile's callbacks, on our File. No close callback: the decoder owns the file and closes it, so it's closed once
// whether vorbisfile opens it or not (a failed ov_open_callbacks leaves the data source alone).
size_t ReadCallback(void* buffer, size_t size, size_t count, void* source)
{
	if (size == 0)
		return 0;

	return static_cast<File*>(source)->Read(buffer, size * count) / size;
}

int SeekCallback(void* source, ogg_int64_t offset, int origin)
{
	return static_cast<File*>(source)->Seek(offset, origin) ? 0 : -1;
}

long TellCallback(void* source)
{
	return (long)static_cast<File*>(source)->Tell();
}

const ov_callbacks Callbacks = { ReadCallback, SeekCallback, nullptr, TellCallback };

std::string ErrorText(long error)
{
	switch (error)
	{
		case OV_EREAD:
			return "read error";

		case OV_ENOTVORBIS:
			return "Ogg, but not Vorbis (Ogg Opus and Ogg FLAC aren't supported)";

		case OV_EVERSION:
			return "unsupported Vorbis version";

		case OV_EBADHEADER:
			return "bad Vorbis header";

		case OV_EBADLINK:
			return "damaged stream";

		default:
			return "Vorbis error " + std::to_string(error);
	}
}

struct VorbisFileDeleter
{
	void operator()(OggVorbis_File* vorbisFile) const
	{
		ov_clear(vorbisFile);

		delete vorbisFile;
	}
};

// Heap-allocated: vorbisfile's state points into itself, so it can't move once open
using VorbisFilePtr = std::unique_ptr<OggVorbis_File, VorbisFileDeleter>;

class VorbisDecoder : public Decoder
{
public:
	VorbisDecoder(std::unique_ptr<File> file, VorbisFilePtr vorbisFile, uint32_t sampleRate, size_t numChannels,
		uint64_t numFrames)
		: Decoder(Format::Vorbis, sampleRate, numChannels, numFrames), file(std::move(file)),
		vorbisFile(std::move(vorbisFile))
	{
	}

protected:
	size_t ReadFrames(std::span<float> output) override
	{
		size_t channels = GetNumChannels();
		size_t frames = output.size() / channels;

		if ((missingFrames == 0) && (pendingFrames == 0))
		{
			if (!DecodePacket())
				return 0;
		}

		// Silence where a damaged stretch of the file lost frames, before the audio that follows it
		if (missingFrames > 0)
		{
			size_t silent = (size_t)std::min<uint64_t>(frames, missingFrames);

			std::fill_n(output.begin(), silent * channels, 0.0f);

			missingFrames -= silent;

			return silent;
		}

		size_t copy = std::min(frames, pendingFrames);

		for (size_t channel = 0; channel < channels; channel++)
		{
			const float* source = pending[channel] + pendingOffset;

			for (size_t frame = 0; frame < copy; frame++)
				output[(frame * channels) + channel] = source[frame];
		}

		pendingOffset += copy;
		pendingFrames -= copy;

		return copy;
	}

	void SeekFrame(uint64_t frame) override
	{
		int result = ov_pcm_seek(vorbisFile.get(), (ogg_int64_t)frame);

		if (result < 0)
			throw DecodeError("Can't seek in " + PathToUtf8(file->GetPath()) + ": " + ErrorText(result));

		pendingFrames = 0;
		missingFrames = 0;
		decodedEnd = frame;
	}

private:
	// Decodes the next packet into pending (valid until vorbisfile is next called); false at the end of the file
	bool DecodePacket()
	{
		while (true)
		{
			float** pcm = nullptr;
			int link = 0;

			long read = ov_read_float(vorbisFile.get(), &pcm, INT_MAX, &link);

			// A gap in the data: vorbisfile goes on from the next good page, and the gap shows below as a jump in the
			// position
			if (read == OV_HOLE)
				continue;

			if (read < 0)
				throw DecodeError("Can't decode " + PathToUtf8(file->GetPath()) + ": " + ErrorText(read));

			if (read == 0)
				return false;

			// Where this packet belongs: frames lost before it are made up with silence, so the rest stays in time
			// (and the file still comes to ov_pcm_total frames)
			ogg_int64_t end = ov_pcm_tell(vorbisFile.get());
			ogg_int64_t start = end - read;

			if (end >= 0)
			{
				if (start > (ogg_int64_t)decodedEnd)
					missingFrames = (uint64_t)start - decodedEnd;

				decodedEnd = (uint64_t)end;
			}

			pending = pcm;
			pendingOffset = 0;
			pendingFrames = (size_t)read;

			return true;
		}
	}

	// Declared first, destroyed last: vorbisfile reads it until ov_clear
	std::unique_ptr<File> file;
	VorbisFilePtr vorbisFile;

	float** pending = nullptr;
	size_t pendingOffset = 0;
	size_t pendingFrames = 0;
	uint64_t missingFrames = 0;
	uint64_t decodedEnd = 0;
};

}

std::unique_ptr<Decoder> OpenVorbis(std::unique_ptr<File> file)
{
	std::string name = PathToUtf8(file->GetPath());

	auto opening = std::make_unique<OggVorbis_File>();

	int result = ov_open_callbacks(file.get(), opening.get(), nullptr, 0, Callbacks);

	// On failure vorbisfile has already cleared its state
	if (result < 0)
		throw DecodeError("Can't open " + name + ": " + ErrorText(result));

	VorbisFilePtr vorbisFile(opening.release());

	vorbis_info* info = ov_info(vorbisFile.get(), 0);

	if ((info == nullptr) || (info->channels < 1) || (info->rate < 1))
		throw DecodeError("Can't open " + name + ": " + ErrorText(OV_EBADHEADER));

	// A chained file (several streams one after another) must keep one format: Read() can't change it midway
	long links = ov_streams(vorbisFile.get());

	for (long link = 1; link < links; link++)
	{
		vorbis_info* linkInfo = ov_info(vorbisFile.get(), (int)link);

		if ((linkInfo == nullptr) || (linkInfo->channels != info->channels) || (linkInfo->rate != info->rate))
			throw DecodeError("Can't open " + name + ": chained streams with different sample rates or channel counts");
	}

	ogg_int64_t numFrames = ov_pcm_total(vorbisFile.get(), -1);

	if (numFrames < 0)
		throw DecodeError("Can't open " + name + ": " + ErrorText((long)numFrames));

	return std::make_unique<VorbisDecoder>(std::move(file), std::move(vorbisFile), (uint32_t)info->rate,
		(size_t)info->channels, (uint64_t)numFrames);
}

}
