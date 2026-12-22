#pragma once

// Zero-latency convolution with an impulse response of any length.
//
//   AudioDsp::Convolver<float> convolver;
//
//   convolver.SetImpulse(impulse);                          // allocates: not on the audio thread
//   convolver.SetScheduler(AudioDsp::Worker::GetShared());    // optional: long responses' later stages on a thread
//   ...
//   convolver.Process(input, output);                       // audio thread
//
// The impulse response is split into stages of growing partition size (non-uniform partitioned convolution). The head
// (HeadBlockSize partitions) runs on the audio thread at zero latency, for any host block size. Each later stage has
// partitions StageGrowth times the previous stage's and starts at twice its own partition size in the response, which
// gives its work for a block a whole partition's worth of time: either spread in steps over the head blocks on the
// audio thread (the default), or run as a Job by a JobScheduler such as a Worker thread. Both give the same output,
// bit for bit; a scheduler that falls behind costs audio-thread CPU, not audio. A short impulse response (up to twice
// the second stage's partition size: 2048 samples with the defaults) is all head and never uses the scheduler.
//
// ConvolutionKernel holds the impulse response's partition spectra: immutable once made, so several convolvers (the
// channels of a stereo reverb) can share one, and it can be built on a loader thread.

#include <cstddef>
#include <memory>
#include <span>
#include <vector>

#include "Sample.h"
#include "Job.h"

namespace AudioDsp
{

struct ConvolutionOptions
{
	// Partition size of the head, the zero-latency stage on the audio thread: a power of two from 16
	size_t HeadBlockSize = 128;

	// Each later stage's partitions are this many times the previous stage's
	size_t StageGrowth = 8;

	// The largest partition size: the stage that reaches it takes the rest of the impulse response
	size_t MaxBlockSize = 8192;
};

template <Sample T>
class Convolver;

template <Sample T>
class ConvolutionKernel
{
public:
	// Allocates and transforms: build it off the audio thread. Throws std::invalid_argument for invalid options.
	static std::shared_ptr<const ConvolutionKernel> Create(std::span<const T> impulse, const ConvolutionOptions& options = {});

	~ConvolutionKernel();

	size_t GetLength() const
	{
		return length;
	}

	// The number of stages; stage 0 is the head
	size_t GetNumStages() const
	{
		return stages.size();
	}

	// The partition size of stage index
	size_t GetBlockSize(size_t index) const;

private:
	friend class Convolver<T>;

	struct Stage;

	ConvolutionKernel() = default;

	size_t length = 0;
	std::vector<std::unique_ptr<Stage>> stages;
};

template <Sample T>
class Convolver
{
public:
	Convolver();
	~Convolver();

	Convolver(const Convolver&) = delete;
	Convolver& operator=(const Convolver&) = delete;

	// Same as SetKernel(ConvolutionKernel<T>::Create(impulse, options))
	void SetImpulse(std::span<const T> impulse, const ConvolutionOptions& options = {});

	// Allocates the state for the kernel and starts from silence. Not on the audio thread, and not while Process() runs.
	void SetKernel(std::shared_ptr<const ConvolutionKernel<T>> newKernel);

	const std::shared_ptr<const ConvolutionKernel<T>>& GetKernel() const
	{
		return kernel;
	}

	// Who runs the later stages' work: nullptr (the default) for the audio thread itself, in steps, or a scheduler
	// such as Worker::GetShared(). Not on the audio thread, and not while Process() runs.
	void SetScheduler(std::shared_ptr<JobScheduler> newScheduler);

	// Back to silence. Not while Process() runs.
	void Reset();

	// Convolves input into output (the same length; they may be the same buffer). Silence without a kernel.
	void Process(std::span<const T> input, std::span<T> output);

private:
	class Head;
	class Stage;

	std::shared_ptr<const ConvolutionKernel<T>> kernel;
	std::shared_ptr<JobScheduler> scheduler;

	std::unique_ptr<Head> head;
	std::vector<std::unique_ptr<Stage>> stages;
	size_t headFill = 0;
};

extern template class ConvolutionKernel<float>;
extern template class ConvolutionKernel<double>;
extern template class Convolver<float>;
extern template class Convolver<double>;

}
