#pragma once

// Real FFT: GetSize() samples to GetNumBins() = GetSize() / 2 + 1 complex bins, DC through Nyquist, and back.
//
// Backed by pffft (deps/pffft): SIMD for float and double alike, so double costs about what its wider data does.
//
// Callers own the buffers, which must be SIMD_ALIGNMENT aligned (AlignedVector does it). Init() allocates; Forward()
// and Inverse() don't, so an instance can be used on the audio thread. An instance holds its own work buffer, so use
// one per thread.

#include <complex>
#include <cstddef>
#include <memory>
#include <span>
#include <type_traits>

#include "Sample.h"
#include "AlignedVector.h"

struct PFFFT_Setup;
struct PFFFTD_Setup;

namespace AudioDsp
{

template <Sample T>
class RealFFT
{
public:
	RealFFT() = default;

	// Same as default construction and Init(size)
	explicit RealFFT(size_t size);

	RealFFT(RealFFT&&) noexcept = default;
	RealFFT& operator=(RealFFT&&) noexcept = default;

	// Sets the size and allocates. The size must be 2^a * 3^b * 5^c with a >= 5 (any power of two from 32): see
	// IsValidSize(). Throws std::invalid_argument otherwise.
	void Init(size_t size);

	static bool IsValidSize(size_t size);

	size_t GetSize() const
	{
		return size;
	}

	size_t GetNumBins() const
	{
		return (size / 2) + 1;
	}

	// time: GetSize() samples; spectrum: GetNumBins() bins. The imaginary parts of the DC and Nyquist bins are 0.
	void Forward(std::span<const T> time, std::span<std::complex<T>> spectrum);

	// spectrum: GetNumBins() bins; time: GetSize() samples, GetSize() times the true inverse (unscaled: fold
	// GetInverseScale() into your own scaling). The imaginary parts of the DC and Nyquist bins are ignored.
	// The spectrum is used in place and restored before returning, so it is unchanged afterwards.
	void Inverse(std::span<std::complex<T>> spectrum, std::span<T> time);

	// The factor that makes Inverse() the true inverse: 1 / GetSize()
	T GetInverseScale() const
	{
		return T(1) / (T)size;
	}

private:
	using Setup = std::conditional_t<std::same_as<T, float>, PFFFT_Setup, PFFFTD_Setup>;

	struct SetupDeleter
	{
		void operator()(Setup* setup) const;
	};

	size_t size = 0;
	std::unique_ptr<Setup, SetupDeleter> setup;
	AlignedVector<T> work;
};

extern template class RealFFT<float>;
extern template class RealFFT<double>;

}
