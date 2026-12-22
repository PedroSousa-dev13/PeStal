// Derived from TONE3000's PitchShift (https://github.com/tone-3000/tone3000-plugin, plugin/src/PitchShift.cpp),
// MIT License, Copyright (c) 2026 TONE3000 (see THIRD-PARTY-NOTICES.txt).

#include <math.h>
#include <cmath>
#include <cassert>
#include <algorithm>

#include "PitchShifter.h"
#include "Internal/Simd.h"

namespace AudioDsp
{

// Tuning, all in ms so every rate behaves the same. The values are the ones the original's bench settled on.

// A drift splice crossfades over FADE_MS when its lag matches well and stretches toward FADE_MAX_MS as the match
// worsens (ncc from FADE_NCC_HI down to FADE_NCC_LO). On a dissonant chord no lag lines every partial up; a short
// fade turns each mismatched partial's phase step into a click, a long one spreads it below the chord. FADE_MIN_MS is
// the shortest fade the geometry plans for: a splice landing at the far end of its range has only that much buffer
// left to fade in.
static constexpr double FADE_MS = 30.0;
static constexpr double FADE_MAX_MS = 120.0;
static constexpr double FADE_MIN_MS = 6.0;
static constexpr double FADE_NCC_HI = 0.95;
static constexpr double FADE_NCC_LO = 0.6;
static constexpr double ONSET_FADE_MS = 2.0;		// Crossfade of an onset re-sync
static constexpr double MAX_CORR_MS = 25.0;			// Correlation window (capped at the buffer)
static constexpr double ONSET_SPAN_MS = 4.0;		// An onset re-sync lands within this of the floor
static constexpr double REFRACTORY_MS = 40.0;		// One re-sync per attack
static constexpr double DETECTOR_HPF_HZ = 600.0;	// Attacks are HF-rich, low fundamentals never ripple it
static constexpr double DETECTOR_SMOOTH_MS = 2.0;
static constexpr int HISTORY_SKIP_CELLS = 5;		// The attack itself is not its own reference
static constexpr double ONSET_OVER_MIN = 7.94;		// 9 dB over the recent floor ...
static constexpr double ONSET_OVER_MAX = 3.98;		// ... and 6 dB over the recent ceiling (a new peak; a beating dyad
													// swings its HF energy by less)

// Lag search granularity: 4 samples at 48 kHz, refined to the sample around the coarse best. Free in quality, 3x
// cheaper than exhaustive.
static constexpr double COARSE_STEP_RATE = 12000.0;

// A drift splice is predictable (the tap approaches the buffer end at a known rate), so its lag search is spread over
// the samples of this lead instead of running as one burst: at a 16-sample host buffer the burst alone (400-800 us at
// 48 kHz) blew the callback budget and clicked.
static constexpr double SEARCH_LEAD_MS = 4.0;

// An upshift tap gains on the write head, so every fade and every search lead spends buffer at the drift rate (three
// samples a sample at +24). Whatever they leave is the range of jumps a splice may choose from, and a splice is only
// clean at a whole number of periods: the range has to be at least a period long for every note to have one. Half the
// buffer is kept for it; where the fades and the lead don't fit beside that (above +8 on the 20 ms buffer, +11 on
// 30 ms) they shrink to make room. Smaller shares keep longer fades but leave notes whose period the range misses
// off-pitch.
static constexpr double UPSHIFT_LAND_SHARE = 0.5;

// A pitch change smaller than this (in ratio; ~1.7 st around unity) keeps a pending search: the landing moves by at
// most the change times the lead, ~20 samples, which the landing range's margins cover.
static constexpr double SEARCH_KEEP_RATIO = 0.1;

// Fade-in and mix blends: every transition passes through a mix, never a jump
static constexpr double BLEND_SECONDS = 0.025;

static constexpr double PI = 3.14159265358979323846;

template <Sample T>
void PitchShifter<T>::Ring::Init(int minSize)
{
	size = 1;

	while (size < minSize)
		size <<= 1;

	buf.assign((size_t)size * 2, 0.0f);
	mask = (uint32_t)(size - 1);
}

template <Sample T>
void PitchShifter<T>::Ring::Clear()
{
	std::fill(buf.begin(), buf.end(), 0.0f);
}

template <Sample T>
T PitchShifter<T>::Ring::Read(double pos) const
{
	int64_t i = (int64_t)floor(pos);
	T t = (T)(pos - (double)i);

	T xm1 = At(i - 1);
	T x0 = At(i);
	T x1 = At(i + 1);
	T x2 = At(i + 2);

	T c = T(0.5) * (x1 - xm1);
	T v = x0 - x1;
	T w = c + v;
	T a = w + v + T(0.5) * (x2 - x0);
	T b = w + a;

	return ((a * t - b) * t + c) * t + x0;
}

template <Sample T>
void PitchShifter<T>::LinearSmoother::Init(double sampleRate, double rampSeconds)
{
	rampSamples = std::max(1, (int)floor(sampleRate * rampSeconds));

	SetCurrentAndTarget(target);
}

template <Sample T>
void PitchShifter<T>::LinearSmoother::SetCurrentAndTarget(float value)
{
	current = target = value;
	stepsLeft = 0;
}

template <Sample T>
void PitchShifter<T>::LinearSmoother::SetTarget(float value)
{
	if (value == target)
		return;

	target = value;
	stepsLeft = rampSamples;
	step = (target - current) / (float)rampSamples;
}

template <Sample T>
float PitchShifter<T>::LinearSmoother::GetNext()
{
	if (stepsLeft <= 0)
		return target;

	current += step;

	if (--stepsLeft == 0)
		current = target;

	return current;
}

template <Sample T>
PitchShifter<T>::PitchShifter()
{
}

template <Sample T>
PitchShifter<T>::~PitchShifter()
{
}

template <Sample T>
void PitchShifter<T>::Init(double newSampleRate)
{
	InitEngine(newSampleRate, (double)GetWindowMs(Window::Ms60), SEARCH_LEAD_MS);
}

template <Sample T>
void PitchShifter<T>::InitEngine(double newSampleRate, double maxWindowMs, double newSearchLeadMs)
{
	sampleRate = newSampleRate;
	searchLeadMs = newSearchLeadMs;

	fadeLen = std::max(8, (int)(sampleRate * FADE_MS * 0.001));
	fadeMaxLen = std::max(fadeLen, (int)(sampleRate * FADE_MAX_MS * 0.001));
	fadeMinLen = std::max(8, (int)(sampleRate * FADE_MIN_MS * 0.001));
	onsetFadeLen = std::max(8, (int)(sampleRate * ONSET_FADE_MS * 0.001));
	onsetSpan = (int)(sampleRate * ONSET_SPAN_MS * 0.001);
	refractory = (int)(sampleRate * REFRACTORY_MS * 0.001);
	searchLead = std::max(1, (int)(sampleRate * searchLeadMs * 0.001));
	cellLen = std::max(1, (int)(sampleRate * 0.001));
	coarseStep = std::max(1, (int)lround(sampleRate / COARSE_STEP_RATE));
	hpA = exp(-2.0 * PI * DETECTOR_HPF_HZ / sampleRate);
	smoothA = exp(-1.0 / (sampleRate * DETECTOR_SMOOTH_MS * 0.001));

	// Rings hold the largest window plus the correlation reach behind the farthest candidate and the overshoot of a
	// late search and of a downshift tap running deeper through the longest fade
	int maxCorr = (int)(sampleRate * MAX_CORR_MS * 0.001);
	int reach = (int)(sampleRate * maxWindowMs * 0.001) + maxCorr + fadeMaxLen + 2 * searchLead + 64;

	for (auto& ring : rings)
		ring.Init(reach);

	control.Init(reach);
	ref.assign((size_t)maxCorr, T(0));

	wetMix.Init(sampleRate, BLEND_SECONDS);
	mixSmoother.Init(sampleRate, BLEND_SECONDS);
	mixSmoother.SetCurrentAndTarget(mix);

	ApplyWindow();

	Reset();
}

template <Sample T>
void PitchShifter<T>::Reset()
{
	ResetState();

	// The fade-in follows once the ring is primed (see primeLeft)
	wetMix.SetCurrentAndTarget(0.0f);
}

template <Sample T>
void PitchShifter<T>::SetSemitones(float newSemitones)
{
	if (newSemitones == semitones)
		return;

	semitones = newSemitones;

	double newRatio = pow(2.0, (double)semitones / 12.0);

	// A pending search was planned for the old drift: its candidates were shifted by the distance the tap covers
	// during the lead. A small same-direction change (a knob sweep, a block at a time) moves the landing by a few
	// samples, inside the margins the landing range keeps, so the plan stands; a sweep never arrives at the buffer
	// end without one. A direction flip or a big jump would land the tap off the buffer, so those start over.
	auto direction = [this](double r) { return (r > speed) ? 1 : ((r < speed) ? -1 : 0); };

	if ((direction(newRatio) != direction(ratio)) || (fabs(newRatio - ratio) > SEARCH_KEEP_RATIO))
		search = Search();

	ratio = newRatio;

	if (sampleRate > 0)
		UpdateFadeRange();
}

template <Sample T>
void PitchShifter<T>::SetWindow(Window newWindow)
{
	if (newWindow == window)
		return;

	window = newWindow;

	// The rings are sized for the largest window and stay valid; a tap now outside the new range gets an ordinary
	// splice back in (the drift logic sees its delay past the end). Only a pending search, planned for the old
	// range, is dropped.
	if (sampleRate > 0)
		ApplyWindow();

	search = Search();
}

template <Sample T>
void PitchShifter<T>::SetMix(float newMix)
{
	newMix = std::clamp(newMix, 0.0f, 1.0f);

	if (newMix == mix)
		return;

	mix = newMix;

	mixSmoother.SetTarget(mix);
}

template <Sample T>
size_t PitchShifter<T>::GetLatencySamples() const
{
	return (size_t)((dMin + dMax) / 2);
}

template <Sample T>
void PitchShifter<T>::ApplyWindow()
{
	dMin = (int)GetMinDelaySamples(sampleRate);
	dMax = (windowMs > 0) ? (int)(sampleRate * windowMs * 0.001) : (int)GetWindowSamples(window, sampleRate);
	corrLen = std::min(dMax, (int)(sampleRate * MAX_CORR_MS * 0.001));

	UpdateFadeRange();
}

// The longest drift fade and the search lead this ratio and window allow. An upshift tap gains on the write head, so
// one cycle spends buffer on the fade that lands the tap, the next search's lead and the fade after it, all at the
// drift rate (landLo in Process()). The longest fade is held to a sixth of the range, and where the cycle would
// leave less than UPSHIFT_LAND_SHARE of the buffer to land in, the fade and the lead scale down together until it
// does. A downshift tap only runs deeper, which costs ring memory, not range, so it keeps the full span and the full
// lead.
template <Sample T>
void PitchShifter<T>::UpdateFadeRange()
{
	double drift = fabs(speed - ratio);
	double hi = fadeMaxLen;
	double lead = searchLead;
	int floorLen = fadeMinLen;

	if (ratio > speed)
	{
		hi = std::max<double>(fadeMinLen, std::min(hi, (double)(dMax - dMin) / (6.0 * drift)));

		double cost = drift * (2.0 * hi + lead + 4.0) + 6.0;
		double budget = dMax * (1.0 - UPSHIFT_LAND_SHARE);

		if (cost > budget)
		{
			double scale = budget / cost;

			hi *= scale;
			lead *= scale;
			floorLen = 8;
		}
	}

	fadeHi = std::max(floorLen, (int)hi);
	fadeLo = std::min(fadeLen, fadeHi);
	searchLeadNow = std::max(1, (int)lead);
}

// Delay floor the tap may approach at the current ratio: an upshift tap gains on the write head during a fade, so
// the floor moves out to keep the interpolator behind the newest sample
template <Sample T>
int PitchShifter<T>::LowGuard(double headSpeed) const
{
	return std::max(dMin, (int)(std::max(0.0, ratio - headSpeed) * fadeHi) + 4);
}

// Fade length for a drift splice whose best lag matched with ncc, within room, the samples the destination tap can
// fade before it runs out of buffer
template <Sample T>
int PitchShifter<T>::FadeFor(double ncc, double room) const
{
	double t = std::clamp((FADE_NCC_HI - ncc) / (FADE_NCC_HI - FADE_NCC_LO), 0.0, 1.0);
	double len = fadeLo + t * (fadeHi - fadeLo);

	return std::max(8, (int)std::min(len, room));
}

template <Sample T>
void PitchShifter<T>::ResetState()
{
	for (auto& ring : rings)
		ring.Clear();

	control.Clear();

	// Start at the floor
	rA = rB = (double)(written - dMin);
	primeLeft = dMin + 8;
	fading = false;
	search = Search();

	hpZ1 = hpZ2 = 0.0;
	eHf = 0.0;
	minHist.fill(1e9f);
	maxHist.fill(0.0f);
	minAcc = 1e9;
	maxAcc = 0.0;
	lastOnset = -(1 << 30);
	pendingOnset = -1;
	pendingChecked = false;
}

// Normalised cross-correlation of the reference with the corrLen control samples ending at b
template <Sample T>
double PitchShifter<T>::NccAt(int64_t b) const
{
	const T* y = control.WindowEndingAt(b, corrLen);
	const T* x = ref.data();

	double sxy = Internal::DotProduct(x, y, (size_t)corrLen);
	double syy = Internal::DotProduct(y, y, (size_t)corrLen);

	return sxy / (sqrt(refXX * syy) + 1e-9);
}

// Start scoring candidate delays [lo, hi] against the tap's waveform now, spread over lead samples (0: all at once,
// for the onset re-sync)
template <Sample T>
void PitchShifter<T>::BeginSearch(int lo, int hi, int lead)
{
	search.active = true;
	search.ready = false;
	search.now0 = written - 1;
	search.a0 = (int64_t)floor(rA);
	search.lo = lo;
	search.hi = std::max(lo, hi);
	search.next = lo;
	search.bestScore = -1e9;
	search.bestDelay = lo;

	const T* x = control.WindowEndingAt(search.a0, corrLen);

	std::copy(x, x + corrLen, ref.begin());

	refXX = 0.0;

	for (int i = 0; i < corrLen; i++)
		refXX += (double)x[i] * x[i];

	int candidates = (search.hi - search.lo) / coarseStep + 1;

	search.perSample = (lead > 0) ? ((candidates + lead - 1) / lead) : candidates;
}

template <Sample T>
void PitchShifter<T>::Consider(int d)
{
	double curDelay = (double)(search.now0 - search.a0);
	double jump = std::max(1.0, fabs(curDelay - (double)d));
	double ncc = NccAt(search.now0 - d);
	double score = -(1.0 - ncc) / jump;

	if (score > search.bestScore)
	{
		search.bestScore = score;
		search.bestDelay = d;
		search.bestNcc = ncc;
	}
}

// Scores up to count coarse candidates; on the last one refines to the sample around the best and publishes the jump
template <Sample T>
void PitchShifter<T>::StepSearch(int count)
{
	while ((count-- > 0) && (search.next <= search.hi))
	{
		Consider(search.next);

		search.next += coarseStep;
	}

	if (search.next > search.hi)
	{
		if (coarseStep > 1)
		{
			int best = search.bestDelay;
			int lo = std::max(search.lo, best - coarseStep + 1);
			int hi = std::min(search.hi, best + coarseStep - 1);

			for (int d = lo; d <= hi; d++)
			{
				if (d != best)
					Consider(d);
			}
		}

		search.resultJump = (search.now0 - search.bestDelay) - search.a0;
		search.active = false;
		search.ready = true;
	}
}

// Crossfade to the tap position rA + jump, the one the search just found. A plan kept across a pitch change (see
// SetSemitones()) is checked here: a destination ahead of the write head or off the ring is dropped and the next
// sample plans afresh.
template <Sample T>
void PitchShifter<T>::StartFade(int64_t jump, int fadeSamples)
{
	search.ready = false;

	double destDelay = (double)(written - 1) - (rA + (double)jump);

	if ((destDelay < 2.0) || (destDelay > (double)rings[0].GetSize() - 8.0))
		return;

	// Keep rA's fraction so the splice is a pure integer lag
	rB = rA + (double)jump;
	fading = true;
	fade = 0.0;
	fadeInc = 1.0 / fadeSamples;
	fadeNcc = std::clamp(search.bestNcc, 0.0, 1.0);
}

// Runs the detector on one control sample; true on a pick attack
template <Sample T>
bool PitchShifter<T>::DetectOnset(double x)
{
	int64_t now = written - 1;

	// y = x - x[-1] + a * y[-1]
	double hp = x - hpZ1 + hpA * hpZ2;

	hpZ1 = x;
	hpZ2 = hp;

	eHf = smoothA * eHf + (1.0 - smoothA) * hp * hp;

	int64_t cellNow = now / cellLen;

	if (((now % cellLen) == 0) && (now > 0))
	{
		// Commit the finished cell
		size_t prev = (size_t)((cellNow - 1) % HISTORY_CELLS);

		minHist[prev] = (float)minAcc;
		maxHist[prev] = (float)maxAcc;
		minAcc = 1e9;
		maxAcc = 0.0;
	}

	minAcc = std::min(minAcc, eHf);
	maxAcc = std::max(maxAcc, eHf);

	double recentMin = 1e9;
	double recentMax = 0.0;

	for (int back = HISTORY_SKIP_CELLS; back < HISTORY_CELLS; back++)
	{
		size_t cell = (size_t)((cellNow - back + 4 * HISTORY_CELLS) % HISTORY_CELLS);

		recentMin = std::min(recentMin, (double)minHist[cell]);
		recentMax = std::max(recentMax, (double)maxHist[cell]);
	}

	return (eHf > 1e-7) && (eHf > recentMin * ONSET_OVER_MIN) && (eHf > recentMax * ONSET_OVER_MAX);
}

template <Sample T>
void PitchShifter<T>::Process(ChannelView<const T> inputView, ChannelView<T> outputView)
{
	assert(inputView.GetNumFrames() == outputView.GetNumFrames());

	size_t numChannels = std::min({ inputView.GetNumChannels(), outputView.GetNumChannels(), MAX_CHANNELS });
	size_t count = outputView.GetNumFrames();

	if ((sampleRate <= 0) || (numChannels == 0) || (count == 0))
		return;

	// Raw channel pointers for the loop: span indexing is bounds-checked in debug builds
	const T* input[MAX_CHANNELS];
	T* output[MAX_CHANNELS];

	for (size_t ch = 0; ch < numChannels; ch++)
	{
		input[ch] = inputView.GetChannel(ch).data();
		output[ch] = outputView.GetChannel(ch).data();
	}

	Run<false>(input, 0, output, numChannels, count);
}

template <Sample T>
bool PitchShifter<T>::WriteSourceFrame(const T* const* input, size_t sourceFrames, size_t numChannels, bool detect)
{
	int64_t now = written++;
	int64_t frame = now - origin;
	bool inside = (frame >= 0) && (frame < (int64_t)sourceFrames);
	T controlValue = T(0);

	for (size_t ch = 0; ch < numChannels; ch++)
	{
		T x = inside ? input[ch][frame] : T(0);

		rings[ch].Write(now, x);
		controlValue += x;
	}

	controlValue *= T(1) / (T)numChannels;
	control.Write(now, controlValue);

	return detect && DetectOnset(controlValue);
}

template <Sample T>
template <bool Source>
size_t PitchShifter<T>::Run(const T* const* input, size_t sourceFrames, T* const* output, size_t numChannels, size_t count)
{
	T channelScale = T(1) / (T)numChannels;

	// The head's speed: a constant in the live shifter, so its loop is the one it always was
	const double headSpeed = Source ? speed : 1.0;

	// How far the tap's delay moves over a search lead / a fade. The lead is padded by a few samples so a planned
	// search always completes before the tap reaches the trigger.
	double drift = fabs(headSpeed - ratio);
	double leadDrift = drift * (searchLeadNow + 4);
	int leadDriftI = (int)ceil(leadDrift);

	// An upshift fade always runs fadeHi (fadeLo meets it there); a downshift one is planned for the shortest and gets
	// whatever room the landing has
	int fadeDrift = (int)ceil(drift * ((ratio > headSpeed) ? fadeHi : fadeMinLen));

	// Source mode: the frames whose tap was inside the recording
	double sourceEnd = (double)(origin + (int64_t)sourceFrames);
	size_t produced = 0;

	for (size_t i = 0; i < count; i++)
	{
		int64_t now;
		double delay;
		bool onset = false;
		T dry[MAX_CHANNELS];

		if constexpr (Source)
		{
			// The head moves on by the speed; the frames it passes are written (none, one or several)
			head += headSpeed;

			while (written <= (int64_t)floor(head))
				onset |= WriteSourceFrame(input, sourceFrames, numChannels);

			now = written - 1;
			delay = head - rA;
		}
		else
		{
			now = written++;

			T controlValue = T(0);

			for (size_t ch = 0; ch < numChannels; ch++)
			{
				T x = input[ch][i];

				dry[ch] = x;
				rings[ch].Write(now, x);
				controlValue += x;
			}

			controlValue *= channelScale;
			control.Write(now, controlValue);

			delay = (double)now - rA;
			onset = DetectOnset(controlValue);
		}

		int guard = LowGuard(headSpeed);

		// Where a splice may land (delay at splice time). Downshift (the tap slower than the head): anywhere from the
		// floor up to where the shortest fade and the next search's lead still fit before dMax. Upshift: the mirror
		// image above the guard. The onset re-sync targets the front of that range.
		int landLo = (ratio > headSpeed) ? std::min(guard + fadeDrift + leadDriftI + 2, dMax) : dMin;
		int landHi = (ratio < headSpeed) ? std::max(dMin, dMax - fadeDrift - leadDriftI - 2) : dMax;

		if constexpr (Source)
		{
			// An attack waits for the tap; one a tap has reached is done with. It is registered at its first frame,
			// and becomes the detector's reference at once (a re-trigger needs a fresh dip), or the detector keeps
			// firing through the attack and its frame slides later.
			if (onset && ((now - lastOnset) > refractory))
			{
				pendingOnset = now;
				pendingChecked = false;
				lastOnset = now;

				minHist.fill((float)eHf);
				maxHist.fill((float)eHf);
				minAcc = maxAcc = eHf;
			}

			double front = fading ? std::max(rA, rB) : rA;

			if ((pendingOnset >= 0) && (front >= (double)pendingOnset))
				pendingOnset = -1;

			// A fade running when the attack comes is hurried to end before either tap reaches it (less a few
			// samples), so the re-sync after it still lands the attack
			if (fading && (pendingOnset >= 0) && !pendingChecked)
			{
				double lead = ((double)pendingOnset - front) / ratio - 8.0;
				double left = (1.0 - fade) / fadeInc;

				if (lead < left)
					fadeInc = (lead > 1.0) ? ((1.0 - fade) / lead) : (1.0 - fade);
			}
		}

		if (!fading)
		{
			bool resync = false;
			int resyncLo = landLo;

			if constexpr (Source)
			{
				// The whole source is there, so the tap can splice either way: every attack is brought to land at the
				// front of the landing range. The attack is e behind the head; the tap reaches it at delay
				// e + speed * (delay - e) / ratio as things are, and at landLo from a landing at L.
				if ((pendingOnset >= 0) && !pendingChecked)
				{
					double e = head - (double)pendingOnset;
					double arrival = e + headSpeed * (delay - e) / ratio;

					if (fabs(arrival - (landLo + 0.5 * onsetSpan)) > (0.5 * onsetSpan))
					{
						double landing = e + (landLo - e) * ratio / headSpeed;

						// The tap only reaches the attack from behind it. Above 1x the attack can already be nearer the
						// head than landLo (it recedes faster than the delay grows): then it lands just behind the
						// attack, which comes as soon as it can.
						landing = std::max(landing, e + 8.0);

						resyncLo = std::clamp((int)lround(landing), guard, dMax);
						resync = true;
					}

					pendingChecked = true;
				}
			}
			else
				resync = onset && ((now - lastOnset) > refractory) && (delay > (landLo + onsetSpan));

			if (resync)
			{
				// Onset re-sync: a pick attack brings the tap to the front of the buffer, so attacks arrive with the
				// floor delay wherever the tap was. A small search, run at once.
				lastOnset = now;

				BeginSearch(resyncLo, std::min(resyncLo + onsetSpan, dMax), 0);
				StepSearch(search.perSample);
				StartFade(search.resultJump, onsetFadeLen);

				// The attack becomes the reference: a re-trigger needs a fresh dip
				minHist.fill((float)eHf);
				maxHist.fill((float)eHf);
				minAcc = maxAcc = eHf;
			}
			else if (ratio < headSpeed)
			{
				// Drift splice, downshift: the tap falls back toward dMax. The search is planned a lead early; a
				// candidate that will have delay dL when the splice comes has delay dL - leadDrift now, so the
				// candidate range is the landing range shifted toward the head. If the plan is late (the ratio or
				// window just changed) the tap simply overshoots dMax by the lead; the rings have the room.
				if (!search.active && !search.ready && (delay >= (dMax - leadDrift)))
				{
					int lo = std::max(4, landLo - leadDriftI);

					BeginSearch(lo, std::max(lo, landHi - leadDriftI), searchLeadNow);
				}

				// Source mode: a splice that would jump over an attack the tap hasn't played yet waits until it has,
				// or the stretch it skips (past 1x) takes the attack with it. The tap overshoots dMax meanwhile, by
				// the drift over the attack's distance; the rings have the room.
				bool holdForAttack = false;

				if constexpr (Source)
					holdForAttack = (pendingOnset >= 0) && ((rA + (double)search.resultJump) > ((double)pendingOnset - 16.0));

				if (search.ready && (delay >= dMax) && !holdForAttack)
				{
					// The destination keeps drifting deeper while it fades in, so it may fade for as long as it
					// takes to reach the end itself (less the lead the next search needs)
					double dest = delay - (double)search.resultJump;
					double room = ((double)dMax - dest - leadDrift - 2.0) / drift;

					StartFade(search.resultJump, FadeFor(search.bestNcc, room));
				}
			}
			else if (ratio > headSpeed)
			{
				// Upshift: the tap gains on the write head toward the guard; the candidates sit deeper than where
				// they will land. The guard already leaves room for the longest fade.
				if (!search.active && !search.ready && (delay <= (guard + leadDrift)))
					BeginSearch(landLo + leadDriftI, landHi + leadDriftI, searchLeadNow);

				if (search.ready && (delay <= guard))
					StartFade(search.resultJump, FadeFor(search.bestNcc, fadeHi));
			}
		}

		if (search.active)
			StepSearch(search.perSample);

		// Read. The fade is a raised cosine; taps that don't correlate add in power rather than amplitude, so the
		// gains are normalised by the taps' correlation (r = 1 leaves the plain complementary fade, r = 0 is the
		// equal-power one), and the level holds through the fade either way.
		T gainA = T(1);
		T gainB = T(0);

		if (fading)
		{
			gainB = (T)(0.5 - 0.5 * cos(PI * fade));
			gainA = T(1) - gainB;

			T r = (T)fadeNcc;
			T norm = std::sqrt(gainA * gainA + gainB * gainB + T(2) * gainA * gainB * r);

			gainA /= norm;
			gainB /= norm;

			fade += fadeInc;
		}

		if constexpr (Source)
		{
			// No dry to blend against: the output is the tap
			if (rA < sourceEnd)
				produced = i + 1;

			for (size_t ch = 0; ch < numChannels; ch++)
			{
				T wet = rings[ch].Read(rA);

				if (fading)
					wet = wet * gainA + gainB * rings[ch].Read(rB);

				output[ch][i] = wet;
			}
		}
		else
		{
			if ((primeLeft > 0) && (--primeLeft == 0))
				wetMix.SetTarget(1.0f);

			// The wet fades in against the untouched input. Mix is the dry/wet blend inside that: the dry it
			// crossfades against is the input held by the floor, because attacks re-sync the tap to the floor.
			// Without it the dry would lead the shift by the tap's drift and comb against it.
			T fadeIn = (T)wetMix.GetNext();
			T mixNow = (T)mixSmoother.GetNext();

			for (size_t ch = 0; ch < numChannels; ch++)
			{
				T wet = rings[ch].Read(rA);

				if (fading)
					wet = wet * gainA + gainB * rings[ch].Read(rB);

				T dryRef = rings[ch].At(now - dMin);
				T mixOut = dryRef + mixNow * (wet - dryRef);

				output[ch][i] = (T(1) - fadeIn) * dry[ch] + fadeIn * mixOut;
			}
		}

		if (fading && (fade >= 1.0))
		{
			rA = rB;
			fading = false;
		}

		rA += ratio;
		rB += ratio;
	}

	return Source ? produced : count;
}

template class PitchShifter<float>;
template class PitchShifter<double>;

// The source loop, for TimeStretcher (an explicit class instantiation leaves member templates out)
template size_t PitchShifter<float>::Run<true>(const float* const*, size_t, float* const*, size_t, size_t);
template size_t PitchShifter<double>::Run<true>(const double* const*, size_t, double* const*, size_t, size_t);

}
