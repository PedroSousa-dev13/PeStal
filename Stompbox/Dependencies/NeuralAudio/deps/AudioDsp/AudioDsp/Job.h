#pragma once

// Background work for real-time DSP: a Job is a piece of work an audio-thread object (the owner) hands to a
// JobScheduler to run on another thread, and collects later.
//
// The owner never depends on the scheduler for correctness: when it needs the result and the job hasn't run, the owner
// takes it back and runs it on the audio thread itself (if it is already running, the owner waits for it). A slow or
// stalled scheduler costs audio-thread CPU, never audio.
//
// AudioDsp::Worker is the library's scheduler (a thread). Implement JobScheduler to run jobs your own way, for example
// spread across cores by a host's own thread management.

#include <atomic>
#include <cstddef>
#include <cstdint>

namespace AudioDsp
{

class JobScheduler;

class Job
{
public:
	virtual ~Job() = default;

	// For schedulers: true while the job waits to run
	bool IsPending() const
	{
		return state.load(std::memory_order_acquire) == PENDING;
	}

	// For schedulers: runs the job if it is still pending (the owner may have taken it back first). Any thread.
	void Run();

	// For schedulers, a priority hint: the samples of audio between the job being scheduled and its result being due
	size_t GetSlackSamples() const
	{
		return slackSamples;
	}

protected:
	// The work itself
	virtual void Execute() = 0;

	// For the owner, on the audio thread: marks the job pending and hands it to the scheduler
	void Submit(JobScheduler& scheduler);

	// For the owner, on the audio thread: returns once the job has run, running it here if it is still pending
	void Complete();

	size_t slackSamples = 0;

private:
	static constexpr uint32_t IDLE = 0;
	static constexpr uint32_t PENDING = 1;
	static constexpr uint32_t RUNNING = 2;
	static constexpr uint32_t DONE = 3;

	bool TryClaim()
	{
		uint32_t expected = PENDING;

		return state.compare_exchange_strong(expected, RUNNING, std::memory_order_acq_rel);
	}

	void RunClaimed();

	std::atomic<uint32_t> state { IDLE };
};

// Runs jobs on other threads. Owners call Add() and Remove() off the audio thread, Schedule() on it.
class JobScheduler
{
public:
	virtual ~JobScheduler() = default;

	// Off the audio thread, before the job is first scheduled. The job stays valid until Remove() returns.
	virtual void Add(Job* job) = 0;

	// Off the audio thread. Once this returns, the scheduler must not touch the job again: wait for it if it is
	// running.
	virtual void Remove(Job* job) = 0;

	// On the audio thread, with the job pending: run it soon by calling job->Run() on any thread. Must not block or
	// allocate.
	virtual void Schedule(Job* job) = 0;
};

}
