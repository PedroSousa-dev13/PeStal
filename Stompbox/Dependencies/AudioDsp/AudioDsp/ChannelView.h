#pragma once

#include <cassert>
#include <cstddef>
#include <span>
#include <type_traits>

#include "Sample.h"

namespace AudioDsp
{

// Non-owning view of multichannel audio: an array of channel pointers (planar, as hosts deliver it) and a frame count.
// T is the sample type, const for input. Copy it by value; it is a pointer and three sizes.
//
// A writable view converts to a read-only one, and a host's float** builds either directly. Input and output views
// passed to a Process() may be the same buffers (in-place); partly overlapping ones are not supported.
template <typename T>
	requires Sample<std::remove_const_t<T>>
class ChannelView
{
public:
	ChannelView() = default;

	ChannelView(T* const* channels, size_t numChannels, size_t numFrames)
		: channels(channels), numChannels(numChannels), numFrames(numFrames)
	{
	}

	size_t GetNumChannels() const
	{
		return numChannels;
	}

	size_t GetNumFrames() const
	{
		return numFrames;
	}

	std::span<T> GetChannel(size_t channel) const
	{
		assert(channel < numChannels);

		return std::span<T>(channels[channel] + startFrame, numFrames);
	}

	// The count frames starting at start (relative to this view)
	ChannelView SubFrames(size_t start, size_t count) const
	{
		assert((start + count) <= numFrames);

		ChannelView view(channels, numChannels, count);

		view.startFrame = startFrame + start;

		return view;
	}

	operator ChannelView<const T>() const
		requires (!std::is_const_v<T>)
	{
		return ChannelView<const T>(channels, numChannels, numFrames + startFrame).SubFrames(startFrame, numFrames);
	}

private:
	T* const* channels = nullptr;
	size_t numChannels = 0;
	size_t numFrames = 0;
	size_t startFrame = 0;
};

}
