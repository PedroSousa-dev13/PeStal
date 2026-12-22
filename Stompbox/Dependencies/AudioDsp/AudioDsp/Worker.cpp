#include <algorithm>
#include <cassert>

#include "Worker.h"

namespace AudioDsp
{

void Job::Run()
{
	if (TryClaim())
		RunClaimed();
}

void Job::RunClaimed()
{
	Execute();

	state.store(DONE, std::memory_order_release);
	state.notify_all();
}

void Job::Submit(JobScheduler& scheduler)
{
	assert(state.load(std::memory_order_relaxed) == IDLE);

	state.store(PENDING, std::memory_order_release);

	scheduler.Schedule(this);
}

void Job::Complete()
{
	uint32_t current = state.load(std::memory_order_acquire);

	if (current == IDLE)
		return;

	// Still waiting: the scheduler was too slow, so run it here
	if ((current == PENDING) && TryClaim())
	{
		RunClaimed();
	}
	else
	{
		// Running elsewhere: wait for it to finish
		while ((current = state.load(std::memory_order_acquire)) != DONE)
			state.wait(current, std::memory_order_acquire);
	}

	state.store(IDLE, std::memory_order_relaxed);
}

Worker::Worker()
{
	thread = std::thread([this]() { ThreadMain(); });
}

Worker::~Worker()
{
	quit.store(true, std::memory_order_release);

	wake.store(1, std::memory_order_release);
	wake.notify_one();

	thread.join();

	assert(jobs.empty());
}

std::shared_ptr<Worker> Worker::GetShared()
{
	static std::mutex sharedMutex;
	static std::weak_ptr<Worker> shared;

	std::lock_guard<std::mutex> lock(sharedMutex);

	std::shared_ptr<Worker> worker = shared.lock();

	if (!worker)
	{
		worker = std::make_shared<Worker>();
		shared = worker;
	}

	return worker;
}

void Worker::Add(Job* job)
{
	std::lock_guard<std::mutex> lock(jobsMutex);

	jobs.push_back(job);
}

void Worker::Remove(Job* job)
{
	// The thread holds the mutex while it runs a job, so once we have it the job isn't running
	std::lock_guard<std::mutex> lock(jobsMutex);

	jobs.erase(std::remove(jobs.begin(), jobs.end(), job), jobs.end());
}

void Worker::Schedule(Job*)
{
	// The job is already marked pending: wake the thread to look
	wake.store(1, std::memory_order_release);
	wake.notify_one();
}

void Worker::ThreadMain()
{
	while (true)
	{
		wake.wait(0, std::memory_order_acquire);

		// Clear the flag before looking, so a job scheduled (or a quit) while we look wakes us again. An exchange, so
		// we see the quit of any wake we clear.
		wake.exchange(0, std::memory_order_acq_rel);

		if (quit.load(std::memory_order_acquire))
			return;

		std::lock_guard<std::mutex> lock(jobsMutex);

		// Run pending jobs, the most urgent (least slack) first, until none is left
		while (true)
		{
			Job* next = nullptr;

			for (Job* job : jobs)
			{
				if (job->IsPending() && ((next == nullptr) || (job->GetSlackSamples() < next->GetSlackSamples())))
					next = job;
			}

			if (next == nullptr)
				break;

			next->Run();
		}
	}
}

}
