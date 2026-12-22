#pragma once

// AudioDsp's C API, for C# (CSharp/AudioDsp) and other languages that can call C.
//
// Each class is an opaque handle with a set of functions per sample type: _f for float, _d for double (the C++
// templates' two instances). Create and Init allocate; the rest don't, and are for the audio thread. A handle is used
// by one thread at a time.
//
// Functions that can fail return a AudioDspResult (create returns NULL); audiodsp_get_last_error() then says why, for the
// calling thread. C++ exceptions never cross this boundary.
//
// The shared library is built once per instruction set on x64 (audiodsp-capi and audiodsp-capi-avx2, which needs AVX2
// and FMA); audiodsp_get_instruction_set() says which one this is.

#include <stddef.h>

#if defined(_WIN32)
#if defined(AUDIODSP_CAPI_EXPORTS)
#define AUDIODSP_CAPI __declspec(dllexport)
#else
#define AUDIODSP_CAPI __declspec(dllimport)
#endif
#else
#define AUDIODSP_CAPI __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C"
{
#endif

typedef enum AudioDspResult
{
	AUDIODSP_OK = 0,
	AUDIODSP_INVALID_ARGUMENT = 1,
	AUDIODSP_OUT_OF_MEMORY = 2,
	AUDIODSP_ERROR = 3
} AudioDspResult;

// The library's version, "major.minor.patch"
AUDIODSP_CAPI const char* audiodsp_get_version(void);

// What this build was compiled for: "avx2", "sse2", "neon" or "scalar"
AUDIODSP_CAPI const char* audiodsp_get_instruction_set(void);

// Why this thread's last failed call failed ("" if none has)
AUDIODSP_CAPI const char* audiodsp_get_last_error(void);

// PitchShifter (AudioDsp/PitchShifter.h)

typedef struct AudioDspPitchShifterF AudioDspPitchShifterF;
typedef struct AudioDspPitchShifterD AudioDspPitchShifterD;

// The windows (the delay buffer the read tap drifts across) set_window takes
typedef enum AudioDspPitchShifterWindow
{
	AUDIODSP_PITCH_SHIFTER_WINDOW_20MS = 0,
	AUDIODSP_PITCH_SHIFTER_WINDOW_30MS = 1,
	AUDIODSP_PITCH_SHIFTER_WINDOW_40MS = 2,
	AUDIODSP_PITCH_SHIFTER_WINDOW_60MS = 3
} AudioDspPitchShifterWindow;

// The most channels process shifts (more are left as they are)
#define AUDIODSP_PITCH_SHIFTER_MAX_CHANNELS 2

AUDIODSP_CAPI AudioDspPitchShifterF* audiodsp_pitchshifter_create_f(void);
AUDIODSP_CAPI void audiodsp_pitchshifter_destroy_f(AudioDspPitchShifterF* shifter);
AUDIODSP_CAPI AudioDspResult audiodsp_pitchshifter_init_f(AudioDspPitchShifterF* shifter, double sampleRate);
AUDIODSP_CAPI void audiodsp_pitchshifter_reset_f(AudioDspPitchShifterF* shifter);
AUDIODSP_CAPI void audiodsp_pitchshifter_set_semitones_f(AudioDspPitchShifterF* shifter, float semitones);
AUDIODSP_CAPI AudioDspResult audiodsp_pitchshifter_set_window_f(AudioDspPitchShifterF* shifter, int window);
AUDIODSP_CAPI void audiodsp_pitchshifter_set_mix_f(AudioDspPitchShifterF* shifter, float mix);
AUDIODSP_CAPI size_t audiodsp_pitchshifter_get_latency_samples_f(const AudioDspPitchShifterF* shifter);
// input and output: numChannels channel pointers each, numFrames samples per channel; they may be the same buffers
AUDIODSP_CAPI void audiodsp_pitchshifter_process_f(AudioDspPitchShifterF* shifter, const float* const* input,
	float* const* output, size_t numChannels, size_t numFrames);

AUDIODSP_CAPI AudioDspPitchShifterD* audiodsp_pitchshifter_create_d(void);
AUDIODSP_CAPI void audiodsp_pitchshifter_destroy_d(AudioDspPitchShifterD* shifter);
AUDIODSP_CAPI AudioDspResult audiodsp_pitchshifter_init_d(AudioDspPitchShifterD* shifter, double sampleRate);
AUDIODSP_CAPI void audiodsp_pitchshifter_reset_d(AudioDspPitchShifterD* shifter);
AUDIODSP_CAPI void audiodsp_pitchshifter_set_semitones_d(AudioDspPitchShifterD* shifter, float semitones);
AUDIODSP_CAPI AudioDspResult audiodsp_pitchshifter_set_window_d(AudioDspPitchShifterD* shifter, int window);
AUDIODSP_CAPI void audiodsp_pitchshifter_set_mix_d(AudioDspPitchShifterD* shifter, float mix);
AUDIODSP_CAPI size_t audiodsp_pitchshifter_get_latency_samples_d(const AudioDspPitchShifterD* shifter);
AUDIODSP_CAPI void audiodsp_pitchshifter_process_d(AudioDspPitchShifterD* shifter, const double* const* input,
	double* const* output, size_t numChannels, size_t numFrames);

// PitchDetector (AudioDsp/PitchDetector.h)

typedef struct AudioDspPitchDetectorF AudioDspPitchDetectorF;
typedef struct AudioDspPitchDetectorD AudioDspPitchDetectorD;

// A candidate pitch from detect_peaks: Frequency in Hz; Correlation, the sum of x[n] * x[n + period] over the window
// (grows with level); Clarity, Correlation over the window's energy (1 is a perfect repeat)
typedef struct AudioDspPitchPeakF
{
	float Frequency;
	float Correlation;
	float Clarity;
} AudioDspPitchPeakF;

typedef struct AudioDspPitchPeakD
{
	double Frequency;
	double Correlation;
	double Clarity;
} AudioDspPitchPeakD;

AUDIODSP_CAPI AudioDspPitchDetectorF* audiodsp_pitchdetector_create_f(void);
AUDIODSP_CAPI void audiodsp_pitchdetector_destroy_f(AudioDspPitchDetectorF* detector);
AUDIODSP_CAPI AudioDspResult audiodsp_pitchdetector_init_f(AudioDspPitchDetectorF* detector, double sampleRate, size_t windowSize);
AUDIODSP_CAPI size_t audiodsp_pitchdetector_get_window_size_f(const AudioDspPitchDetectorF* detector);
// The pitch in Hz of the window (count must be at least the window size; the first window-size samples are used), or 0
AUDIODSP_CAPI float audiodsp_pitchdetector_detect_pitch_f(AudioDspPitchDetectorF* detector, const float* window, size_t count);
// The window's candidate pitches, highest first, down to minFrequency, with a correlation of at least minCorrelation:
// writes up to maxPeaks to peaks and returns how many
AUDIODSP_CAPI size_t audiodsp_pitchdetector_detect_peaks_f(AudioDspPitchDetectorF* detector, const float* window, size_t count,
	AudioDspPitchPeakF* peaks, size_t maxPeaks, float minCorrelation, double minFrequency);

AUDIODSP_CAPI AudioDspPitchDetectorD* audiodsp_pitchdetector_create_d(void);
AUDIODSP_CAPI void audiodsp_pitchdetector_destroy_d(AudioDspPitchDetectorD* detector);
AUDIODSP_CAPI AudioDspResult audiodsp_pitchdetector_init_d(AudioDspPitchDetectorD* detector, double sampleRate, size_t windowSize);
AUDIODSP_CAPI size_t audiodsp_pitchdetector_get_window_size_d(const AudioDspPitchDetectorD* detector);
AUDIODSP_CAPI double audiodsp_pitchdetector_detect_pitch_d(AudioDspPitchDetectorD* detector, const double* window, size_t count);
AUDIODSP_CAPI size_t audiodsp_pitchdetector_detect_peaks_d(AudioDspPitchDetectorD* detector, const double* window, size_t count,
	AudioDspPitchPeakD* peaks, size_t maxPeaks, double minCorrelation, double minFrequency);

// MagnitudeSpectrum (AudioDsp/MagnitudeSpectrum.h)

typedef struct AudioDspMagnitudeSpectrumF AudioDspMagnitudeSpectrumF;
typedef struct AudioDspMagnitudeSpectrumD AudioDspMagnitudeSpectrumD;

typedef enum AudioDspSpectrumWindow
{
	AUDIODSP_SPECTRUM_WINDOW_RECTANGULAR = 0,
	AUDIODSP_SPECTRUM_WINDOW_HANN = 1
} AudioDspSpectrumWindow;

AUDIODSP_CAPI AudioDspMagnitudeSpectrumF* audiodsp_magnitudespectrum_create_f(void);
AUDIODSP_CAPI void audiodsp_magnitudespectrum_destroy_f(AudioDspMagnitudeSpectrumF* spectrum);
// fftSize: 2^a * 3^b * 5^c with a >= 5
AUDIODSP_CAPI AudioDspResult audiodsp_magnitudespectrum_init_f(AudioDspMagnitudeSpectrumF* spectrum, size_t fftSize, int window);
AUDIODSP_CAPI size_t audiodsp_magnitudespectrum_get_fft_size_f(const AudioDspMagnitudeSpectrumF* spectrum);
// fftSize / 2 + 1
AUDIODSP_CAPI size_t audiodsp_magnitudespectrum_get_num_bins_f(const AudioDspMagnitudeSpectrumF* spectrum);
// The magnitudes of the first fftSize samples of input (inputCount at least fftSize) into the first num_bins entries of
// magnitudes (magnitudeCount at least that); they may be the same buffer
AUDIODSP_CAPI AudioDspResult audiodsp_magnitudespectrum_compute_f(AudioDspMagnitudeSpectrumF* spectrum, const float* input,
	size_t inputCount, float* magnitudes, size_t magnitudeCount);

AUDIODSP_CAPI AudioDspMagnitudeSpectrumD* audiodsp_magnitudespectrum_create_d(void);
AUDIODSP_CAPI void audiodsp_magnitudespectrum_destroy_d(AudioDspMagnitudeSpectrumD* spectrum);
AUDIODSP_CAPI AudioDspResult audiodsp_magnitudespectrum_init_d(AudioDspMagnitudeSpectrumD* spectrum, size_t fftSize, int window);
AUDIODSP_CAPI size_t audiodsp_magnitudespectrum_get_fft_size_d(const AudioDspMagnitudeSpectrumD* spectrum);
AUDIODSP_CAPI size_t audiodsp_magnitudespectrum_get_num_bins_d(const AudioDspMagnitudeSpectrumD* spectrum);
AUDIODSP_CAPI AudioDspResult audiodsp_magnitudespectrum_compute_d(AudioDspMagnitudeSpectrumD* spectrum, const double* input,
	size_t inputCount, double* magnitudes, size_t magnitudeCount);

// EnvelopeFollower (AudioDsp/EnvelopeFollower.h)

typedef struct AudioDspEnvelopeFollowerF AudioDspEnvelopeFollowerF;
typedef struct AudioDspEnvelopeFollowerD AudioDspEnvelopeFollowerD;

// What a sample's level is: |x|, x * x, or x as it is
typedef enum AudioDspEnvelopeDetection
{
	AUDIODSP_ENVELOPE_DETECTION_ABSOLUTE = 0,
	AUDIODSP_ENVELOPE_DETECTION_SQUARED = 1,
	AUDIODSP_ENVELOPE_DETECTION_AS_IS = 2
} AudioDspEnvelopeDetection;

AUDIODSP_CAPI AudioDspEnvelopeFollowerF* audiodsp_envelopefollower_create_f(void);
AUDIODSP_CAPI void audiodsp_envelopefollower_destroy_f(AudioDspEnvelopeFollowerF* follower);
// Times in milliseconds, at least 0 (0 follows at once). Keeps the current envelope.
AUDIODSP_CAPI AudioDspResult audiodsp_envelopefollower_init_f(AudioDspEnvelopeFollowerF* follower, double sampleRate, double attackMs,
	double releaseMs, int detection);
AUDIODSP_CAPI void audiodsp_envelopefollower_reset_f(AudioDspEnvelopeFollowerF* follower, float value);
AUDIODSP_CAPI float audiodsp_envelopefollower_get_value_f(const AudioDspEnvelopeFollowerF* follower);
// Follows count samples; returns the envelope after the last
AUDIODSP_CAPI float audiodsp_envelopefollower_process_f(AudioDspEnvelopeFollowerF* follower, const float* input, size_t count);
// The envelope after each sample into envelope (count samples; may be the same buffer as input)
AUDIODSP_CAPI void audiodsp_envelopefollower_process_envelope_f(AudioDspEnvelopeFollowerF* follower, const float* input,
	float* envelope, size_t count);

AUDIODSP_CAPI AudioDspEnvelopeFollowerD* audiodsp_envelopefollower_create_d(void);
AUDIODSP_CAPI void audiodsp_envelopefollower_destroy_d(AudioDspEnvelopeFollowerD* follower);
AUDIODSP_CAPI AudioDspResult audiodsp_envelopefollower_init_d(AudioDspEnvelopeFollowerD* follower, double sampleRate, double attackMs,
	double releaseMs, int detection);
AUDIODSP_CAPI void audiodsp_envelopefollower_reset_d(AudioDspEnvelopeFollowerD* follower, double value);
AUDIODSP_CAPI double audiodsp_envelopefollower_get_value_d(const AudioDspEnvelopeFollowerD* follower);
AUDIODSP_CAPI double audiodsp_envelopefollower_process_d(AudioDspEnvelopeFollowerD* follower, const double* input, size_t count);
AUDIODSP_CAPI void audiodsp_envelopefollower_process_envelope_d(AudioDspEnvelopeFollowerD* follower, const double* input,
	double* envelope, size_t count);

// TimeStretcher (AudioDsp/TimeStretcher.h): a recording played at a speed, with a pitch shift

typedef struct AudioDspTimeStretcherF AudioDspTimeStretcherF;
typedef struct AudioDspTimeStretcherD AudioDspTimeStretcherD;

AUDIODSP_CAPI AudioDspTimeStretcherF* audiodsp_timestretcher_create_f(void);
AUDIODSP_CAPI void audiodsp_timestretcher_destroy_f(AudioDspTimeStretcherF* stretcher);
// Allocates; goes to the source's start
AUDIODSP_CAPI AudioDspResult audiodsp_timestretcher_init_f(AudioDspTimeStretcherF* stretcher, double sampleRate);
// 0.25 to 4 (clamped)
AUDIODSP_CAPI void audiodsp_timestretcher_set_speed_f(AudioDspTimeStretcherF* stretcher, double speed);
AUDIODSP_CAPI double audiodsp_timestretcher_get_speed_f(const AudioDspTimeStretcherF* stretcher);
AUDIODSP_CAPI void audiodsp_timestretcher_set_semitones_f(AudioDspTimeStretcherF* stretcher, float semitones);
// 20 to 250 ms (clamped); 0: the automatic window, which follows the speed (the default)
AUDIODSP_CAPI void audiodsp_timestretcher_set_window_ms_f(AudioDspTimeStretcherF* stretcher, double windowMs);
// Goes to a source frame; the next process starts there
AUDIODSP_CAPI void audiodsp_timestretcher_set_position_f(AudioDspTimeStretcherF* stretcher, double frame);
// The source frame being heard, as attacks land
AUDIODSP_CAPI double audiodsp_timestretcher_get_position_f(const AudioDspTimeStretcherF* stretcher);
// Plays the source (the whole recording, sourceFrames long, numChannels channels; the same every call) onward into
// numFrames frames of output; returns the frames played from inside the source (fewer at its end)
AUDIODSP_CAPI size_t audiodsp_timestretcher_process_f(AudioDspTimeStretcherF* stretcher, const float* const* source,
	size_t sourceFrames, float* const* output, size_t numChannels, size_t numFrames);

AUDIODSP_CAPI AudioDspTimeStretcherD* audiodsp_timestretcher_create_d(void);
AUDIODSP_CAPI void audiodsp_timestretcher_destroy_d(AudioDspTimeStretcherD* stretcher);
AUDIODSP_CAPI AudioDspResult audiodsp_timestretcher_init_d(AudioDspTimeStretcherD* stretcher, double sampleRate);
AUDIODSP_CAPI void audiodsp_timestretcher_set_speed_d(AudioDspTimeStretcherD* stretcher, double speed);
AUDIODSP_CAPI double audiodsp_timestretcher_get_speed_d(const AudioDspTimeStretcherD* stretcher);
AUDIODSP_CAPI void audiodsp_timestretcher_set_semitones_d(AudioDspTimeStretcherD* stretcher, float semitones);
AUDIODSP_CAPI void audiodsp_timestretcher_set_window_ms_d(AudioDspTimeStretcherD* stretcher, double windowMs);
AUDIODSP_CAPI void audiodsp_timestretcher_set_position_d(AudioDspTimeStretcherD* stretcher, double frame);
AUDIODSP_CAPI double audiodsp_timestretcher_get_position_d(const AudioDspTimeStretcherD* stretcher);
AUDIODSP_CAPI size_t audiodsp_timestretcher_process_d(AudioDspTimeStretcherD* stretcher, const double* const* source,
	size_t sourceFrames, double* const* output, size_t numChannels, size_t numFrames);

// Resampler (AudioDsp/Resampler.h): streaming sample-rate conversion of one channel

typedef struct AudioDspResamplerF AudioDspResamplerF;
typedef struct AudioDspResamplerD AudioDspResamplerD;

AUDIODSP_CAPI AudioDspResamplerF* audiodsp_resampler_create_f(void);
AUDIODSP_CAPI void audiodsp_resampler_destroy_f(AudioDspResamplerF* resampler);
// Allocates. The options as ResamplerOptions: transitionBand 0.05 / attenuationDb 110 / linear phase (minimumPhase 0)
// for files, 0.1 / 100 / minimum phase (1) for real time.
AUDIODSP_CAPI AudioDspResult audiodsp_resampler_init_f(AudioDspResamplerF* resampler, double inputRate, double outputRate,
	size_t maxInputBlock, double transitionBand, double attenuationDb, int minimumPhase);
AUDIODSP_CAPI void audiodsp_resampler_reset_f(AudioDspResamplerF* resampler);
// The most output samples a process call gives for inputCount input samples
AUDIODSP_CAPI size_t audiodsp_resampler_get_max_output_samples_f(const AudioDspResamplerF* resampler, size_t inputCount);
// The delay from input to output, in output samples
AUDIODSP_CAPI double audiodsp_resampler_get_latency_samples_f(const AudioDspResamplerF* resampler);
// Converts input, writing the output samples it completes to output (outputCapacity at least the max output samples
// for inputCount) and their count to produced
AUDIODSP_CAPI AudioDspResult audiodsp_resampler_process_f(AudioDspResamplerF* resampler, const float* input, size_t inputCount,
	float* output, size_t outputCapacity, size_t* produced);

AUDIODSP_CAPI AudioDspResamplerD* audiodsp_resampler_create_d(void);
AUDIODSP_CAPI void audiodsp_resampler_destroy_d(AudioDspResamplerD* resampler);
AUDIODSP_CAPI AudioDspResult audiodsp_resampler_init_d(AudioDspResamplerD* resampler, double inputRate, double outputRate,
	size_t maxInputBlock, double transitionBand, double attenuationDb, int minimumPhase);
AUDIODSP_CAPI void audiodsp_resampler_reset_d(AudioDspResamplerD* resampler);
AUDIODSP_CAPI size_t audiodsp_resampler_get_max_output_samples_d(const AudioDspResamplerD* resampler, size_t inputCount);
AUDIODSP_CAPI double audiodsp_resampler_get_latency_samples_d(const AudioDspResamplerD* resampler);
AUDIODSP_CAPI AudioDspResult audiodsp_resampler_process_d(AudioDspResamplerD* resampler, const double* input, size_t inputCount,
	double* output, size_t outputCapacity, size_t* produced);

#ifdef __cplusplus
}
#endif
