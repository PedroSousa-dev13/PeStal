#include <cassert>
#include <stdexcept>

#include "RealFFT.h"
#include "Internal/PffftApi.h"

namespace AudioDsp
{

using Internal::Pffft;

template <Sample T>
void RealFFT<T>::SetupDeleter::operator()(Setup* setup) const
{
	Pffft<T>::DestroySetup(setup);
}

template <Sample T>
RealFFT<T>::RealFFT(size_t size)
{
	Init(size);
}

template <Sample T>
bool RealFFT<T>::IsValidSize(size_t size)
{
	return (size <= (size_t)(1 << 30)) && Pffft<T>::IsValidSize((int)size);
}

template <Sample T>
void RealFFT<T>::Init(size_t newSize)
{
	if (!IsValidSize(newSize))
		throw std::invalid_argument("RealFFT size must be 2^a * 3^b * 5^c, with a >= 5");

	if ((newSize == size) && setup)
		return;

	setup.reset(Pffft<T>::NewSetup((int)newSize));

	if (!setup)
		throw std::invalid_argument("RealFFT size not supported by pffft");

	size = newSize;

	work.assign(size, T(0));
}

template <Sample T>
void RealFFT<T>::Forward(std::span<const T> time, std::span<std::complex<T>> spectrum)
{
	assert(setup && (time.size() >= size) && (spectrum.size() >= GetNumBins()));
	assert(IsSimdAligned(time.data()) && IsSimdAligned(spectrum.data()));

	size_t nyquist = size / 2;

	// pffft's ordered output is the interleaved bins 0 .. size / 2 - 1, except that bin 0's imaginary slot holds the
	// (real) Nyquist bin: unpack it into bin size / 2
	Pffft<T>::TransformOrdered(setup.get(), time.data(), reinterpret_cast<T*>(spectrum.data()), work.data(), PFFFT_FORWARD);

	spectrum[nyquist] = std::complex<T>(spectrum[0].imag(), T(0));
	spectrum[0] = std::complex<T>(spectrum[0].real(), T(0));
}

template <Sample T>
void RealFFT<T>::Inverse(std::span<std::complex<T>> spectrum, std::span<T> time)
{
	assert(setup && (time.size() >= size) && (spectrum.size() >= GetNumBins()));
	assert(IsSimdAligned(time.data()) && IsSimdAligned(spectrum.data()));

	size_t nyquist = size / 2;

	// Pack the Nyquist bin into bin 0's imaginary slot, as pffft expects, and put bin 0 back afterwards
	std::complex<T> bin0 = spectrum[0];

	spectrum[0] = std::complex<T>(bin0.real(), spectrum[nyquist].real());

	Pffft<T>::TransformOrdered(setup.get(), reinterpret_cast<const T*>(spectrum.data()), time.data(), work.data(), PFFFT_BACKWARD);

	spectrum[0] = bin0;
}

template class RealFFT<float>;
template class RealFFT<double>;

}
