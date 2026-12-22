#pragma once

// pffft's float and double APIs behind one template, for AudioDsp's own .cpp files only: it includes pffft's headers,
// which only the library's build can see.

#include <memory>

#include "pffft.h"
#include "pffft_double.h"

#include "../Sample.h"

namespace AudioDsp::Internal
{

template <Sample T>
struct Pffft;

template <>
struct Pffft<float>
{
	using Setup = PFFFT_Setup;

	static Setup* NewSetup(int size)
	{
		return pffft_new_setup(size, PFFFT_REAL);
	}

	static void DestroySetup(Setup* setup)
	{
		pffft_destroy_setup(setup);
	}

	static bool IsValidSize(int size)
	{
		return pffft_is_valid_size(size, PFFFT_REAL) != 0;
	}

	// Interleaved complex bins (bin 0 holds DC and Nyquist)
	static void TransformOrdered(const Setup* setup, const float* input, float* output, float* work, pffft_direction_t direction)
	{
		pffft_transform_ordered(setup, input, output, work, direction);
	}

	// pffft's internal bin order: only for ZConvolveAccumulate() and transforming back
	static void Transform(const Setup* setup, const float* input, float* output, float* work, pffft_direction_t direction)
	{
		pffft_transform(setup, input, output, work, direction);
	}

	// ab += a * b * scaling, on spectra in pffft's internal order
	static void ZConvolveAccumulate(const Setup* setup, const float* a, const float* b, float* ab, float scaling)
	{
		pffft_zconvolve_accumulate(setup, a, b, ab, scaling);
	}
};

template <>
struct Pffft<double>
{
	using Setup = PFFFTD_Setup;

	static Setup* NewSetup(int size)
	{
		return pffftd_new_setup(size, PFFFT_REAL);
	}

	static void DestroySetup(Setup* setup)
	{
		pffftd_destroy_setup(setup);
	}

	static bool IsValidSize(int size)
	{
		return pffftd_is_valid_size(size, PFFFT_REAL) != 0;
	}

	static void TransformOrdered(const Setup* setup, const double* input, double* output, double* work, pffft_direction_t direction)
	{
		pffftd_transform_ordered(setup, input, output, work, direction);
	}

	static void Transform(const Setup* setup, const double* input, double* output, double* work, pffft_direction_t direction)
	{
		pffftd_transform(setup, input, output, work, direction);
	}

	static void ZConvolveAccumulate(const Setup* setup, const double* a, const double* b, double* ab, double scaling)
	{
		pffftd_zconvolve_accumulate(setup, a, b, ab, scaling);
	}
};

// An owned setup for a real transform of one size. Read-only once made, so threads may share it (each with its own
// work buffer).
template <Sample T>
struct PffftSetupDeleter
{
	void operator()(typename Pffft<T>::Setup* setup) const
	{
		Pffft<T>::DestroySetup(setup);
	}
};

template <Sample T>
using PffftSetupPtr = std::unique_ptr<typename Pffft<T>::Setup, PffftSetupDeleter<T>>;

}
