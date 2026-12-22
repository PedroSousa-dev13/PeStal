#include <algorithm>
#include <cassert>
#include <stdexcept>

#include "Convolution.h"
#include "AlignedVector.h"
#include "Internal/PffftApi.h"

namespace AudioDsp
{

using Internal::Pffft;

// Every stage is uniformly partitioned overlap-save convolution with partition size B and FFT size 2B. Spectra stay
// in pffft's internal order, where pffft multiplies and accumulates them fastest; the inverse transform's 1/(2B) is
// applied in that multiply.

template <Sample T>
struct ConvolutionKernel<T>::Stage
{
	size_t blockSize = 0;
	size_t offset = 0;
	size_t numPartitions = 0;
	Internal::PffftSetupPtr<T> setup;
	AlignedVector<T> spectra;	// numPartitions spectra of 2 * blockSize

	const T* GetPartition(size_t index) const
	{
		return spectra.data() + (index * 2 * blockSize);
	}

	T GetScale() const
	{
		return T(1) / (T)(2 * blockSize);
	}
};

template <Sample T>
ConvolutionKernel<T>::~ConvolutionKernel()
{
}

template <Sample T>
size_t ConvolutionKernel<T>::GetBlockSize(size_t index) const
{
	return stages[index]->blockSize;
}

template <Sample T>
std::shared_ptr<const ConvolutionKernel<T>> ConvolutionKernel<T>::Create(std::span<const T> impulse, const ConvolutionOptions& options)
{
	size_t blockSize = options.HeadBlockSize;

	if ((blockSize < 16) || ((blockSize & (blockSize - 1)) != 0) || !Pffft<T>::IsValidSize((int)(2 * blockSize)))
		throw std::invalid_argument("ConvolutionOptions::HeadBlockSize must be a power of two from 16");

	if ((options.StageGrowth < 2) || ((options.StageGrowth & (options.StageGrowth - 1)) != 0))
		throw std::invalid_argument("ConvolutionOptions::StageGrowth must be a power of two from 2");

	if (options.MaxBlockSize < blockSize)
		throw std::invalid_argument("ConvolutionOptions::MaxBlockSize must be at least HeadBlockSize");

	std::shared_ptr<ConvolutionKernel> kernel(new ConvolutionKernel());

	kernel->length = impulse.size();

	// Stage s covers the response from twice its partition size (0 for the head) to twice the next stage's, so each
	// later stage has one partition's worth of time for its work. The stage whose next one would exceed MaxBlockSize
	// takes the rest.
	size_t covered = 0;

	while (covered < impulse.size())
	{
		size_t nextBlockSize = blockSize * options.StageGrowth;
		bool last = (nextBlockSize > options.MaxBlockSize);
		size_t end = last ? impulse.size() : std::min(impulse.size(), 2 * nextBlockSize);

		auto stage = std::make_unique<Stage>();

		stage->blockSize = blockSize;
		stage->offset = covered;
		stage->numPartitions = (end - covered + blockSize - 1) / blockSize;
		stage->setup.reset(Pffft<T>::NewSetup((int)(2 * blockSize)));

		if (!stage->setup)
			throw std::invalid_argument("ConvolutionOptions give a partition size pffft can't transform");

		assert(kernel->stages.empty() || (stage->offset == (2 * blockSize)));

		size_t fftSize = 2 * blockSize;
		AlignedVector<T> padded(fftSize);
		AlignedVector<T> work(fftSize);

		stage->spectra.assign(stage->numPartitions * fftSize, T(0));

		for (size_t partition = 0; partition < stage->numPartitions; partition++)
		{
			size_t start = covered + (partition * blockSize);
			size_t count = std::min(blockSize, end - start);

			std::fill(padded.begin(), padded.end(), T(0));
			std::copy(impulse.begin() + start, impulse.begin() + start + count, padded.begin());

			Pffft<T>::Transform(stage->setup.get(), padded.data(), stage->spectra.data() + (partition * fftSize), work.data(), PFFFT_FORWARD);
		}

		kernel->stages.push_back(std::move(stage));

		covered = end;
		blockSize = nextBlockSize;
	}

	return kernel;
}

// The head: zero latency. Each Process() chunk transforms the current block as far as it has arrived (the rest still
// zero) and adds its product with partition 0 to the sum of the earlier blocks' products with the later partitions,
// which is computed once per block.
template <Sample T>
class Convolver<T>::Head
{
public:
	Head(const typename ConvolutionKernel<T>::Stage& stage) :
		stage(stage),
		blockSize(stage.blockSize),
		window(2 * blockSize, T(0)),
		spectrum(2 * blockSize, T(0)),
		history(stage.numPartitions * 2 * blockSize, T(0)),
		sum(2 * blockSize, T(0)),
		accumulator(2 * blockSize, T(0)),
		result(2 * blockSize, T(0)),
		work(2 * blockSize, T(0))
	{
	}

	void Reset()
	{
		std::fill(window.begin(), window.end(), T(0));
		std::fill(history.begin(), history.end(), T(0));
		std::fill(sum.begin(), sum.end(), T(0));

		historyPos = 0;
	}

	// Takes count input samples at position fill of the current block. Copies the input before writing the output, so
	// they may be the same.
	void Process(const T* input, T* output, size_t fill, size_t count)
	{
		std::copy(input, input + count, window.begin() + blockSize + fill);

		Pffft<T>::Transform(stage.setup.get(), window.data(), spectrum.data(), work.data(), PFFFT_FORWARD);

		std::copy(sum.begin(), sum.end(), accumulator.begin());

		Pffft<T>::ZConvolveAccumulate(stage.setup.get(), spectrum.data(), stage.GetPartition(0), accumulator.data(), stage.GetScale());
		Pffft<T>::Transform(stage.setup.get(), accumulator.data(), result.data(), work.data(), PFFFT_BACKWARD);

		std::copy(result.begin() + blockSize + fill, result.begin() + blockSize + fill + count, output);
	}

	// The block is complete (the last Process() transformed all of it)
	void EndBlock()
	{
		size_t fftSize = 2 * blockSize;
		size_t numPartitions = stage.numPartitions;

		historyPos = (historyPos + 1) % numPartitions;

		std::copy(spectrum.begin(), spectrum.end(), history.begin() + (historyPos * fftSize));

		// The next block's sum: this block times partition 1, the one before times partition 2, ...
		std::fill(sum.begin(), sum.end(), T(0));

		for (size_t partition = 1; partition < numPartitions; partition++)
		{
			size_t slot = (historyPos + numPartitions + 1 - partition) % numPartitions;

			Pffft<T>::ZConvolveAccumulate(stage.setup.get(), history.data() + (slot * fftSize), stage.GetPartition(partition), sum.data(), stage.GetScale());
		}

		// Overlap-save: this block becomes the first half of the next window
		std::copy(window.begin() + blockSize, window.end(), window.begin());
		std::fill(window.begin() + blockSize, window.end(), T(0));
	}

private:
	const typename ConvolutionKernel<T>::Stage& stage;
	size_t blockSize;

	AlignedVector<T> window;		// The previous block, then the current one
	AlignedVector<T> spectrum;		// Of the window as far as it has arrived
	AlignedVector<T> history;		// The last numPartitions blocks' spectra
	size_t historyPos = 0;
	AlignedVector<T> sum;			// The earlier blocks' contribution to the current one
	AlignedVector<T> accumulator;
	AlignedVector<T> result;
	AlignedVector<T> work;
};

// A later stage. Its input block m is complete at the end of block m; the job for it runs during block m + 1 (as a Job
// on the scheduler, or in steps on the audio thread), and its result plays during block m + 2. The rings: three input
// blocks (m - 1 and m for the job while m + 1 arrives) and two results (the one playing and the one being made).
template <Sample T>
class Convolver<T>::Stage : public Job
{
public:
	Stage(const typename ConvolutionKernel<T>::Stage& stage, size_t headBlockSize) :
		stage(stage),
		blockSize(stage.blockSize),
		numSteps(stage.numPartitions + 2),
		blocks(3 * blockSize, T(0)),
		fftInput(2 * blockSize, T(0)),
		history(stage.numPartitions * 2 * blockSize, T(0)),
		accumulator(2 * blockSize, T(0)),
		fftOutput(2 * blockSize, T(0)),
		results(2 * blockSize, T(0)),
		work(2 * blockSize, T(0))
	{
		slackSamples = blockSize;

		// Inline, the steps are spread over the head blocks of a stage block; the last head block's end (the stage
		// boundary) finishes whatever is left
		size_t slots = std::max<size_t>(1, (blockSize / headBlockSize) - 1);

		stepsPerHeadBlock = (numSteps + slots - 1) / slots;

		Reset();
	}

	void Reset()
	{
		std::fill(blocks.begin(), blocks.end(), T(0));
		std::fill(history.begin(), history.end(), T(0));
		std::fill(results.begin(), results.end(), T(0));

		blockIndex = 0;
		fill = 0;
		historyPos = 0;
		jobBlock = 0;
		step = numSteps;	// No job until the first block is complete
		submitted = false;
	}

	// Takes count input samples (within the current block)
	void Write(const T* input, size_t count)
	{
		std::copy(input, input + count, blocks.begin() + ((blockIndex % 3) * blockSize) + fill);
	}

	// Adds this stage's output for the same samples, and moves on
	void AddOutput(T* output, size_t count)
	{
		const T* playing = results.data() + ((blockIndex % 2) * blockSize) + fill;

		for (size_t i = 0; i < count; i++)
			output[i] += playing[i];

		fill += count;
	}

	// At the end of every head block
	void EndHeadBlock(JobScheduler* scheduler)
	{
		if (fill < blockSize)
		{
			if (scheduler == nullptr)
				RunSteps(stepsPerHeadBlock);

			return;
		}

		// Block complete: the job for the previous one is due now (its result plays from the next block)
		Finish();

		jobBlock = blockIndex;
		step = 0;

		if (scheduler != nullptr)
		{
			submitted = true;

			Submit(*scheduler);
		}

		blockIndex++;
		fill = 0;
	}

	// Makes sure the current job is done
	void Finish()
	{
		if (submitted)
		{
			Complete();

			submitted = false;
		}

		RunSteps(numSteps);
	}

protected:
	void Execute() override
	{
		RunSteps(numSteps);
	}

private:
	void RunSteps(size_t count)
	{
		while ((count > 0) && (step < numSteps))
		{
			RunStep(step++);

			count--;
		}
	}

	// Step 0 transforms the job's input, steps 1 .. numPartitions multiply-accumulate one partition each, the last
	// transforms back
	void RunStep(size_t index)
	{
		size_t fftSize = 2 * blockSize;
		size_t numPartitions = stage.numPartitions;

		if (index == 0)
		{
			const T* previous = blocks.data() + (((jobBlock + 2) % 3) * blockSize);
			const T* current = blocks.data() + ((jobBlock % 3) * blockSize);

			std::copy(previous, previous + blockSize, fftInput.begin());
			std::copy(current, current + blockSize, fftInput.begin() + blockSize);

			historyPos = (historyPos + 1) % numPartitions;

			Pffft<T>::Transform(stage.setup.get(), fftInput.data(), history.data() + (historyPos * fftSize), work.data(), PFFFT_FORWARD);

			std::fill(accumulator.begin(), accumulator.end(), T(0));
		}
		else if (index <= numPartitions)
		{
			size_t partition = index - 1;
			size_t slot = (historyPos + numPartitions - partition) % numPartitions;

			Pffft<T>::ZConvolveAccumulate(stage.setup.get(), history.data() + (slot * fftSize), stage.GetPartition(partition), accumulator.data(), stage.GetScale());
		}
		else
		{
			Pffft<T>::Transform(stage.setup.get(), accumulator.data(), fftOutput.data(), work.data(), PFFFT_BACKWARD);

			std::copy(fftOutput.begin() + blockSize, fftOutput.end(), results.begin() + ((jobBlock % 2) * blockSize));
		}
	}

	const typename ConvolutionKernel<T>::Stage& stage;
	size_t blockSize;
	size_t numSteps;
	size_t stepsPerHeadBlock = 1;

	AlignedVector<T> blocks;		// Ring of 3 input blocks
	size_t blockIndex = 0;			// The block arriving
	size_t fill = 0;

	AlignedVector<T> fftInput;
	AlignedVector<T> history;		// The last numPartitions blocks' spectra
	size_t historyPos = 0;
	AlignedVector<T> accumulator;
	AlignedVector<T> fftOutput;
	AlignedVector<T> results;		// Ring of 2 results
	AlignedVector<T> work;

	size_t jobBlock = 0;			// The input block the current job is for
	size_t step = 0;				// The job's next step
	bool submitted = false;
};

template <Sample T>
Convolver<T>::Convolver()
{
}

template <Sample T>
Convolver<T>::~Convolver()
{
	SetScheduler(nullptr);
}

template <Sample T>
void Convolver<T>::SetImpulse(std::span<const T> impulse, const ConvolutionOptions& options)
{
	SetKernel(ConvolutionKernel<T>::Create(impulse, options));
}

template <Sample T>
void Convolver<T>::SetKernel(std::shared_ptr<const ConvolutionKernel<T>> newKernel)
{
	std::shared_ptr<JobScheduler> keepScheduler = scheduler;

	// Take the old stages' jobs back from the scheduler before they go
	SetScheduler(nullptr);

	stages.clear();
	head.reset();
	headFill = 0;

	kernel = std::move(newKernel);

	if (kernel && (kernel->GetNumStages() > 0))
	{
		head = std::make_unique<Head>(*kernel->stages[0]);

		for (size_t index = 1; index < kernel->GetNumStages(); index++)
			stages.push_back(std::make_unique<Stage>(*kernel->stages[index], kernel->stages[0]->blockSize));
	}

	SetScheduler(keepScheduler);
}

template <Sample T>
void Convolver<T>::SetScheduler(std::shared_ptr<JobScheduler> newScheduler)
{
	if (newScheduler == scheduler)
		return;

	if (scheduler)
	{
		for (auto& stage : stages)
		{
			// A job in flight finishes under the old scheduler
			stage->Finish();

			scheduler->Remove(stage.get());
		}
	}

	scheduler = std::move(newScheduler);

	if (scheduler)
	{
		for (auto& stage : stages)
			scheduler->Add(stage.get());
	}
}

template <Sample T>
void Convolver<T>::Reset()
{
	if (head)
		head->Reset();

	for (auto& stage : stages)
	{
		stage->Finish();
		stage->Reset();
	}

	headFill = 0;
}

template <Sample T>
void Convolver<T>::Process(std::span<const T> input, std::span<T> output)
{
	assert(input.size() == output.size());

	size_t count = std::min(input.size(), output.size());

	if (!head)
	{
		std::fill(output.begin(), output.begin() + count, T(0));

		return;
	}

	size_t headBlockSize = kernel->stages[0]->blockSize;
	JobScheduler* jobScheduler = scheduler.get();
	size_t pos = 0;

	while (pos < count)
	{
		size_t chunk = std::min(count - pos, headBlockSize - headFill);
		const T* in = input.data() + pos;
		T* out = output.data() + pos;

		// The stages take the input before the head writes the output over it
		for (auto& stage : stages)
			stage->Write(in, chunk);

		head->Process(in, out, headFill, chunk);

		for (auto& stage : stages)
			stage->AddOutput(out, chunk);

		headFill += chunk;
		pos += chunk;

		if (headFill == headBlockSize)
		{
			head->EndBlock();

			headFill = 0;

			for (auto& stage : stages)
				stage->EndHeadBlock(jobScheduler);
		}
	}
}

template class ConvolutionKernel<float>;
template class ConvolutionKernel<double>;
template class Convolver<float>;
template class Convolver<double>;

}
