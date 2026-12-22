#include <algorithm>
#include <cmath>

#include "TimeStretcher.h"

namespace AudioDsp
{

// A speed change bigger than this drops a pending lag search, as a pitch change does (PitchShifter's
// SEARCH_KEEP_RATIO): the drift it was planned for has moved too far
static constexpr double SEARCH_KEEP_SPEED = 0.1;

template <Sample T>
double TimeStretcher<T>::GetAutoWindowMs(double speed)
{
	double octaves = std::min(1.0, std::fabs(std::log2(speed)));

	// Whole ms, so a speed slider moving a little doesn't change the window (and drop a search) every block
	return std::round(AUTO_WINDOW_MS + (AUTO_WINDOW_OCTAVE_MS - AUTO_WINDOW_MS) * octaves);
}

template <Sample T>
void TimeStretcher<T>::Init(double sampleRate)
{
	if (autoWindow || (engine.windowMs <= 0))
		engine.windowMs = GetAutoWindowMs(engine.speed);

	engine.InitEngine(sampleRate, MAX_WINDOW_MS, SEARCH_LEAD_MS);

	SetPosition(0.0);
}

template <Sample T>
void TimeStretcher<T>::SetSpeed(double newSpeed)
{
	newSpeed = std::clamp(newSpeed, MIN_SPEED, MAX_SPEED);

	if (newSpeed == engine.speed)
		return;

	// Which way the tap drifts against the head: a flip, or a big change, voids a pending search (see
	// PitchShifter::SetSemitones())
	auto direction = [this](double s) { return (engine.ratio > s) ? 1 : ((engine.ratio < s) ? -1 : 0); };

	if ((direction(newSpeed) != direction(engine.speed)) || (std::fabs(newSpeed - engine.speed) > SEARCH_KEEP_SPEED))
		engine.search = typename PitchShifter<T>::Search();

	engine.speed = newSpeed;

	if (engine.sampleRate > 0)
		engine.UpdateFadeRange();

	if (autoWindow)
		ApplyWindowMs(GetAutoWindowMs(newSpeed));
}

template <Sample T>
void TimeStretcher<T>::SetSemitones(float semitones)
{
	engine.SetSemitones(semitones);
}

template <Sample T>
void TimeStretcher<T>::SetWindowMs(double newWindowMs)
{
	autoWindow = (newWindowMs <= 0);

	ApplyWindowMs(autoWindow ? GetAutoWindowMs(engine.speed) : newWindowMs);
}

template <Sample T>
void TimeStretcher<T>::ApplyWindowMs(double newWindowMs)
{
	newWindowMs = std::clamp(newWindowMs, MIN_WINDOW_MS, MAX_WINDOW_MS);

	if (newWindowMs == engine.windowMs)
		return;

	engine.windowMs = newWindowMs;

	// As PitchShifter::SetWindow(): a tap now past the window splices back in, and a pending search is dropped
	if (engine.sampleRate > 0)
		engine.ApplyWindow();

	engine.search = typename PitchShifter<T>::Search();
}

template <Sample T>
void TimeStretcher<T>::SetPosition(double frame)
{
	seekFrame = std::max(0.0, frame);
	seekPending = true;
}

template <Sample T>
double TimeStretcher<T>::GetAttackDelay() const
{
	// Run()'s landing range, at the current speed and ratio
	double drift = std::fabs(engine.speed - engine.ratio);
	double leadDrift = drift * (engine.searchLeadNow + 4);
	int leadDriftI = (int)std::ceil(leadDrift);
	int fadeDrift = (int)std::ceil(drift * ((engine.ratio > engine.speed) ? engine.fadeHi : engine.fadeMinLen));
	int landLo = (engine.ratio > engine.speed) ?
		std::min(engine.LowGuard(engine.speed) + fadeDrift + leadDriftI + 2, engine.dMax) : engine.dMin;

	return landLo + (engine.onsetSpan * 0.5);
}

template <Sample T>
double TimeStretcher<T>::GetPosition() const
{
	if (seekPending)
		return seekFrame;

	return (engine.head - (double)ORIGIN) - GetAttackDelay();
}

template <Sample T>
size_t TimeStretcher<T>::Process(ChannelView<const T> source, ChannelView<T> output)
{
	size_t numChannels = std::min({ source.GetNumChannels(), output.GetNumChannels(), MAX_CHANNELS });
	size_t count = output.GetNumFrames();

	for (size_t ch = numChannels; ch < output.GetNumChannels(); ch++)
		std::fill_n(output.GetChannel(ch).data(), count, T(0));

	if ((engine.sampleRate <= 0) || (numChannels == 0) || (count == 0))
	{
		for (size_t ch = 0; ch < numChannels; ch++)
			std::fill_n(output.GetChannel(ch).data(), count, T(0));

		return 0;
	}

	const T* input[MAX_CHANNELS];
	T* out[MAX_CHANNELS];

	for (size_t ch = 0; ch < numChannels; ch++)
	{
		input[ch] = source.GetChannel(ch).data();
		out[ch] = output.GetChannel(ch).data();
	}

	size_t sourceFrames = source.GetNumFrames();

	if (seekPending)
	{
		// Start over at the frame: the history behind it written (what the lag searches and the detector look back
		// on), the head the floor delay ahead of it, the tap on it
		int64_t start = (int64_t)std::floor(seekFrame);
		int history = engine.dMax + engine.corrLen + engine.fadeMaxLen + 64;

		engine.written = ORIGIN + start - history;
		engine.ResetState();

		engine.origin = ORIGIN;
		engine.head = (double)ORIGIN + seekFrame + engine.dMin;

		// The detector only looks back over its history cells (50 ms): the frames before them just fill the rings
		int64_t detectFrom = (int64_t)std::floor(engine.head) - (int64_t)(engine.sampleRate * 0.06);

		while (engine.written <= (int64_t)std::floor(engine.head))
			engine.WriteSourceFrame(input, sourceFrames, numChannels, engine.written >= detectFrom);

		engine.rA = engine.rB = (double)ORIGIN + seekFrame;
		engine.lastOnset = engine.written - 1;

		seekPending = false;
	}

	return engine.template Run<true>(input, sourceFrames, out, numChannels, count);
}

template class TimeStretcher<float>;
template class TimeStretcher<double>;

}
