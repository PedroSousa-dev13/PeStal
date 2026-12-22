#pragma once

// AudioDecode's C API, for C# (CSharp/AudioDecode) and other languages that can call C.
//
// A decoder is an opaque handle: audiodecode_open() makes one for a file, audiodecode_close() frees it. A WAV writer
// likewise: audiodecode_wav_writer_open() and audiodecode_wav_writer_close(). A handle is used by one thread at a time.
//
// Functions that can fail return an AudioDecodeResult; audiodecode_get_last_error() then says why, for the calling
// thread. C++ exceptions never cross this boundary.

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#if defined(AUDIODECODE_CAPI_EXPORTS)
#define AUDIODECODE_CAPI __declspec(dllexport)
#else
#define AUDIODECODE_CAPI __declspec(dllimport)
#endif
#else
#define AUDIODECODE_CAPI __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C"
{
#endif

typedef enum AudioDecodeResult
{
	AUDIODECODE_OK = 0,
	AUDIODECODE_INVALID_ARGUMENT = 1,
	AUDIODECODE_OUT_OF_MEMORY = 2,
	// The file can't be decoded: missing, unreadable, not a supported format, or damaged
	AUDIODECODE_DECODE_ERROR = 3,
	AUDIODECODE_ERROR = 4,
	// The file can't be written: can't be created, the disk is full, or the audio is too large for the format
	AUDIODECODE_WRITE_ERROR = 5
} AudioDecodeResult;

typedef enum AudioDecodeFormat
{
	AUDIODECODE_FORMAT_VORBIS = 0,
	AUDIODECODE_FORMAT_WAV = 1,
	AUDIODECODE_FORMAT_MP3 = 2
} AudioDecodeFormat;

typedef enum AudioDecodeWavSampleFormat
{
	AUDIODECODE_WAV_INT16 = 0,
	AUDIODECODE_WAV_INT24 = 1,
	AUDIODECODE_WAV_FLOAT32 = 2
} AudioDecodeWavSampleFormat;

typedef struct AudioDecodeDecoder AudioDecodeDecoder;
typedef struct AudioDecodeWavWriter AudioDecodeWavWriter;

// The library's version, "major.minor.patch" (and a pre-release suffix, if any)
AUDIODECODE_CAPI const char* audiodecode_get_version(void);

// Why this thread's last failed call failed ("" if none has)
AUDIODECODE_CAPI const char* audiodecode_get_last_error(void);

// Opens a file (path in UTF-8) and reads its header. On success *decoder is the new handle; otherwise it's NULL.
AUDIODECODE_CAPI AudioDecodeResult audiodecode_open(const char* path, AudioDecodeDecoder** decoder);

// Frees a decoder and closes its file (NULL is ignored)
AUDIODECODE_CAPI void audiodecode_close(AudioDecodeDecoder* decoder);

AUDIODECODE_CAPI AudioDecodeFormat audiodecode_get_format(const AudioDecodeDecoder* decoder);
AUDIODECODE_CAPI uint32_t audiodecode_get_sample_rate(const AudioDecodeDecoder* decoder);
AUDIODECODE_CAPI size_t audiodecode_get_num_channels(const AudioDecodeDecoder* decoder);

// The length in frames, exact
AUDIODECODE_CAPI uint64_t audiodecode_get_num_frames(const AudioDecodeDecoder* decoder);

// The frame the next read starts at
AUDIODECODE_CAPI uint64_t audiodecode_get_position(const AudioDecodeDecoder* decoder);

// Reads up to numFrames frames of interleaved float samples into output (room for numFrames * channels) and sets
// *framesRead: fewer than numFrames only at the end of the file, then 0
AUDIODECODE_CAPI AudioDecodeResult audiodecode_read(AudioDecodeDecoder* decoder, float* output, size_t numFrames,
	size_t* framesRead);

// Moves to a frame, 0 to the length (beyond: AUDIODECODE_INVALID_ARGUMENT)
AUDIODECODE_CAPI AudioDecodeResult audiodecode_seek(AudioDecodeDecoder* decoder, uint64_t frame);

// Writes numFrames frames of interleaved float samples to a new WAV file (path in UTF-8), replacing any file already
// there: 16 or 24-bit integer (scaled, rounded and clipped) or 32-bit float (as they are). Bad arguments give
// AUDIODECODE_INVALID_ARGUMENT; a file that can't be written, or would be over 4 GB, AUDIODECODE_WRITE_ERROR, and a file
// that fails partway is deleted. See AudioDecode/WavWriter.h.
AUDIODECODE_CAPI AudioDecodeResult audiodecode_write_wav(const char* path, const float* samples, uint64_t numFrames,
	size_t numChannels, uint32_t sampleRate, AudioDecodeWavSampleFormat format);

// Writes a WAV file a block at a time (the same file as audiodecode_write_wav()). Creates the file (path in UTF-8),
// replacing any file already there. On success *writer is the new handle; otherwise it's NULL.
AUDIODECODE_CAPI AudioDecodeResult audiodecode_wav_writer_open(const char* path, size_t numChannels,
	uint32_t sampleRate, AudioDecodeWavSampleFormat format, AudioDecodeWavWriter** writer);

// Appends numFrames frames of interleaved float samples. The header is brought up to date after each call, so the file
// is a valid WAV of what's been written so far: write blocks of thousands of frames, not a few at a time. Over 4 GB
// gives AUDIODECODE_WRITE_ERROR, nothing written and the file kept; a failed write AUDIODECODE_WRITE_ERROR too, with
// the file deleted (writes after it fail).
AUDIODECODE_CAPI AudioDecodeResult audiodecode_wav_writer_write(AudioDecodeWavWriter* writer, const float* samples,
	size_t numFrames);

// Finishes the file and frees the writer (NULL is ignored), whatever the result. AUDIODECODE_WRITE_ERROR if anything
// written didn't reach the file: it's deleted.
AUDIODECODE_CAPI AudioDecodeResult audiodecode_wav_writer_close(AudioDecodeWavWriter* writer);

#ifdef __cplusplus
}
#endif
