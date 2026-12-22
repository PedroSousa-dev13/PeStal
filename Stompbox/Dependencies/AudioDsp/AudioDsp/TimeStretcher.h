#pragma once

// Time stretching and pitch shifting of a recording, together or apart: plays a source (a whole song in memory) at a
// speed, with a pitch shift, in real time.
//
// The engine is PitchShifter's (see PitchShifter.h), run on a recording: its write head advances through the source at
// the speed, and its read tap at the pitch ratio. The delay between them drifts at their difference, and the tap
// splices back across the window where the waveform matches best, crossfading. So speed 0.5 at pitch 0 splices as
// often as pitch +12 at speed 1, and a speed and a pitch that agree (0.5 and -12 semitones) never splice: that is
// tape. Pick attacks re-sync the tap to the front of the window, so they land on time whatever the drift.
//
// The window trades two artifacts. Each splice jumps by up to the window, so a long one makes the beat's timing wander
// and snap back (jittery: 100 ms is, on pitch shifts of songs); a short one splices more often, which at slow speeds
// gets grainy (30 ms splices 22 times a second at 0.5x). So by default it follows the speed (GetAutoWindowMs()): the
// live shifter's 30 ms at speed 1, longer as the speed moves away from it. SetWindowMs() fixes one instead.
//
// GetPosition() is the source frame being heard, as attacks land: the head less the onset latency, smooth (it doesn't
// jump at a splice), for following the music (a chart's notes) against the audio.
//
// Process() never allocates; Init() does. Calls are from the audio thread, Init() aside.

#include <cstddef>

#include "Sample.h"
#include "ChannelView.h"
#include "PitchShifter.h"

namespace AudioDsp
{

template <Sample T>
class TimeStretcher
{
public:
	static constexpr size_t MAX_CHANNELS = PitchShifter<T>::MAX_CHANNELS;

	static constexpr double MIN_SPEED = 0.25;
	static constexpr double MAX_SPEED = 4.0;

	static constexpr double MIN_WINDOW_MS = 20.0;
	static constexpr double MAX_WINDOW_MS = 250.0;

	// The automatic window: at speed 1 (any pitch), and at half or double speed (in between, in proportion to how far
	// the speed is from 1 in octaves; beyond, held)
	static constexpr double AUTO_WINDOW_MS = 30.0;
	static constexpr double AUTO_WINDOW_OCTAVE_MS = 60.0;

	static double GetAutoWindowMs(double speed);

	// Allocates the buffers (for the longest window) and goes to the source's start
	void Init(double sampleRate);

	// Each setter early-outs when the value is unchanged, so they can be called every block. The speed is clamped to
	// MIN_SPEED..MAX_SPEED and the window to MIN_WINDOW_MS..MAX_WINDOW_MS; a window of 0 is the automatic one (the
	// default).
	void SetSpeed(double speed);
	void SetSemitones(float semitones);
	void SetWindowMs(double windowMs);

	double GetWindowMs() const
	{
		return engine.windowMs;
	}

	double GetSpeed() const
	{
		return engine.speed;
	}

	// Goes to a source frame: the next Process() starts there, from silence
	void SetPosition(double frame);

	// The source frame being heard (see above)
	double GetPosition() const;

	// Plays the source onward into output (the channels both have, up to MAX_CHANNELS; others are cleared). The source
	// is the whole recording, the same one every call (it may be filling in as it decodes; past its end is silence).
	// Returns the frames played from inside the source: less than the output's when it reaches the end.
	size_t Process(ChannelView<const T> source, ChannelView<T> output);

private:
	// The drift search runs over this lead: a long window searches more candidates per splice, so it spreads them
	// further (the live shifter's 4 ms suits its 20-60 ms windows)
	static constexpr double SEARCH_LEAD_MS = 20.0;

	// The source's first frame, in the engine's absolute frames: far enough on that the frames before it (the history
	// a seek writes) aren't negative
	static constexpr int64_t ORIGIN = (int64_t)1 << 24;

	// The delay at which attacks land: the front of the landing range, plus half the onset span
	double GetAttackDelay() const;

	// The engine's window, if it differs (a pending search is dropped)
	void ApplyWindowMs(double windowMs);

	PitchShifter<T> engine;
	bool autoWindow = true;
	bool seekPending = true;
	double seekFrame = 0.0;
};

extern template class TimeStretcher<float>;
extern template class TimeStretcher<double>;

}
