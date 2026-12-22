#pragma once

// A JobScheduler with one background thread. Several owners can share one Worker; GetShared() gives a process-wide
// one.

#include <atomic>
#include <memory>
#include <mutex>
#include <thread>
#include <vector>

#include "Job.h"

namespace AudioDsp
{

class Worker : public JobScheduler
{
public:
	// Starts the thread
	Worker();

	// Stops and joins the thread. All jobs must have been removed.
	~Worker() override;

	Worker(const Worker&) = delete;
	Worker& operator=(const Worker&) = delete;

	// A worker shared by everyone who asks, made on first use. It is reference-counted, so its thread stops when the
	// last user lets go of it, not at program or plugin unload (joining a thread while a DLL unloads can deadlock).
	static std::shared_ptr<Worker> GetShared();

	void Add(Job* job) override;
	void Remove(Job* job) override;
	void Schedule(Job* job) override;

private:
	void ThreadMain();

	// Held by the thread while it looks for and runs jobs, and by Add() and Remove()
	std::mutex jobsMutex;
	std::vector<Job*> jobs;

	// Set by Schedule() (and the destructor) to wake the thread
	std::atomic<uint32_t> wake { 0 };
	std::atomic<bool> quit { false };

	std::thread thread;
};

}
