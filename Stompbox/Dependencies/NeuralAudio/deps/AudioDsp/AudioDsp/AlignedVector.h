#pragma once

#include <cstddef>
#include <cstdint>
#include <new>
#include <vector>

namespace AudioDsp
{

// Alignment of buffers passed to SIMD code (RealFFT's included): 32 bytes, enough for AVX
inline constexpr size_t SIMD_ALIGNMENT = 32;

inline bool IsSimdAligned(const void* ptr)
{
	return (reinterpret_cast<std::uintptr_t>(ptr) % SIMD_ALIGNMENT) == 0;
}

template <typename T, size_t Alignment = SIMD_ALIGNMENT>
struct AlignedAllocator
{
	using value_type = T;

	template <typename U>
	struct rebind
	{
		using other = AlignedAllocator<U, Alignment>;
	};

	AlignedAllocator() noexcept = default;

	template <typename U>
	AlignedAllocator(const AlignedAllocator<U, Alignment>&) noexcept
	{
	}

	T* allocate(size_t n)
	{
		return static_cast<T*>(::operator new(n * sizeof(T), std::align_val_t(Alignment)));
	}

	void deallocate(T* ptr, size_t) noexcept
	{
		::operator delete(ptr, std::align_val_t(Alignment));
	}

	template <typename U>
	bool operator==(const AlignedAllocator<U, Alignment>&) const noexcept
	{
		return true;
	}
};

// A std::vector whose data is SIMD_ALIGNMENT aligned
template <typename T>
using AlignedVector = std::vector<T, AlignedAllocator<T>>;

}
