#pragma once

#include <bit>
#include <cstddef>
#include <cstdint>

// NaN and infinity checks on the bits: release builds use fast math, where the compiler may assume std::isfinite is
// always true.
inline bool IsFiniteSample(float sample)
{
	return (std::bit_cast<std::uint32_t>(sample) & 0x7f800000u) != 0x7f800000u;
}

inline bool AllFinite(const float* samples, std::size_t count)
{
	bool finite = true;

	for (std::size_t i = 0; i < count; i++)
		finite &= IsFiniteSample(samples[i]);

	return finite;
}
