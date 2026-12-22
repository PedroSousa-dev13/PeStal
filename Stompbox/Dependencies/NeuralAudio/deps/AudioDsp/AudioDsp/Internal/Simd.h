#pragma once

// SIMD for AudioDsp's own .cpp files, where compilers don't vectorize a loop themselves (MSVC doesn't vectorize
// floating-point sums, even split into lanes). AVX2 with FMA on x86 when built for it (/arch:AVX2,
// -march=x86-64-v3: the C API's second x64 build), else SSE2 (always there on x64); NEON on Arm (doubles only on
// 64-bit Arm); plain lanes elsewhere. FMA rounds once where SSE2 rounds twice, so the AVX2 build's sums differ from
// the SSE2 build's in the last bits.

#include <cstddef>

#if defined(__AVX2__)
#define AUDIODSP_SIMD_AVX2 1
#include <immintrin.h>
#elif defined(__SSE2__) || defined(_M_X64) || (defined(_M_IX86_FP) && (_M_IX86_FP >= 2))
#define AUDIODSP_SIMD_SSE2 1
#include <emmintrin.h>
#elif defined(__ARM_NEON) || defined(_M_ARM64)
#define AUDIODSP_SIMD_NEON 1
#include <arm_neon.h>
#if defined(__aarch64__) || defined(_M_ARM64)
#define AUDIODSP_SIMD_NEON_DOUBLE 1
#endif
#endif

namespace AudioDsp::Internal
{

// The number of values DotProduct() takes at a time: fastest with counts a multiple of it (the rest go one by one)
constexpr size_t DOT_PRODUCT_BLOCK = 16;

// Sum of a[i] * b[i]. Any alignment.
inline float DotProduct(const float* a, const float* b, size_t count)
{
	size_t blocks = count - (count % DOT_PRODUCT_BLOCK);
	float tail = 0;

	for (size_t i = blocks; i < count; i++)
		tail += a[i] * b[i];

#if defined(AUDIODSP_SIMD_AVX2)
	__m256 sum0 = _mm256_setzero_ps();
	__m256 sum1 = _mm256_setzero_ps();
	__m256 sum2 = _mm256_setzero_ps();
	__m256 sum3 = _mm256_setzero_ps();
	size_t i = 0;

	// Four sums in flight (an FMA takes four cycles), two blocks at a time, then the odd block
	for (; (i + 32) <= blocks; i += 32)
	{
		sum0 = _mm256_fmadd_ps(_mm256_loadu_ps(a + i), _mm256_loadu_ps(b + i), sum0);
		sum1 = _mm256_fmadd_ps(_mm256_loadu_ps(a + i + 8), _mm256_loadu_ps(b + i + 8), sum1);
		sum2 = _mm256_fmadd_ps(_mm256_loadu_ps(a + i + 16), _mm256_loadu_ps(b + i + 16), sum2);
		sum3 = _mm256_fmadd_ps(_mm256_loadu_ps(a + i + 24), _mm256_loadu_ps(b + i + 24), sum3);
	}

	if (i < blocks)
	{
		sum0 = _mm256_fmadd_ps(_mm256_loadu_ps(a + i), _mm256_loadu_ps(b + i), sum0);
		sum1 = _mm256_fmadd_ps(_mm256_loadu_ps(a + i + 8), _mm256_loadu_ps(b + i + 8), sum1);
	}

	__m256 sum = _mm256_add_ps(_mm256_add_ps(sum0, sum1), _mm256_add_ps(sum2, sum3));
	float lanes[4];

	_mm_storeu_ps(lanes, _mm_add_ps(_mm256_castps256_ps128(sum), _mm256_extractf128_ps(sum, 1)));

	return ((lanes[0] + lanes[1]) + (lanes[2] + lanes[3])) + tail;
#elif defined(AUDIODSP_SIMD_SSE2)
	__m128 sum0 = _mm_setzero_ps();
	__m128 sum1 = _mm_setzero_ps();
	__m128 sum2 = _mm_setzero_ps();
	__m128 sum3 = _mm_setzero_ps();

	for (size_t i = 0; i < blocks; i += 16)
	{
		sum0 = _mm_add_ps(sum0, _mm_mul_ps(_mm_loadu_ps(a + i), _mm_loadu_ps(b + i)));
		sum1 = _mm_add_ps(sum1, _mm_mul_ps(_mm_loadu_ps(a + i + 4), _mm_loadu_ps(b + i + 4)));
		sum2 = _mm_add_ps(sum2, _mm_mul_ps(_mm_loadu_ps(a + i + 8), _mm_loadu_ps(b + i + 8)));
		sum3 = _mm_add_ps(sum3, _mm_mul_ps(_mm_loadu_ps(a + i + 12), _mm_loadu_ps(b + i + 12)));
	}

	float lanes[4];

	_mm_storeu_ps(lanes, _mm_add_ps(_mm_add_ps(sum0, sum1), _mm_add_ps(sum2, sum3)));

	return ((lanes[0] + lanes[1]) + (lanes[2] + lanes[3])) + tail;
#elif defined(AUDIODSP_SIMD_NEON)
	float32x4_t sum0 = vdupq_n_f32(0);
	float32x4_t sum1 = vdupq_n_f32(0);
	float32x4_t sum2 = vdupq_n_f32(0);
	float32x4_t sum3 = vdupq_n_f32(0);

	for (size_t i = 0; i < blocks; i += 16)
	{
		sum0 = vmlaq_f32(sum0, vld1q_f32(a + i), vld1q_f32(b + i));
		sum1 = vmlaq_f32(sum1, vld1q_f32(a + i + 4), vld1q_f32(b + i + 4));
		sum2 = vmlaq_f32(sum2, vld1q_f32(a + i + 8), vld1q_f32(b + i + 8));
		sum3 = vmlaq_f32(sum3, vld1q_f32(a + i + 12), vld1q_f32(b + i + 12));
	}

	float lanes[4];

	vst1q_f32(lanes, vaddq_f32(vaddq_f32(sum0, sum1), vaddq_f32(sum2, sum3)));

	return ((lanes[0] + lanes[1]) + (lanes[2] + lanes[3])) + tail;
#else
	float sums[8] = {};

	for (size_t i = 0; i < blocks; i += 8)
	{
		for (size_t k = 0; k < 8; k++)
			sums[k] += a[i + k] * b[i + k];
	}

	return (((sums[0] + sums[1]) + (sums[2] + sums[3])) + ((sums[4] + sums[5]) + (sums[6] + sums[7]))) + tail;
#endif
}

inline double DotProduct(const double* a, const double* b, size_t count)
{
	size_t blocks = count - (count % DOT_PRODUCT_BLOCK);
	double tail = 0;

	for (size_t i = blocks; i < count; i++)
		tail += a[i] * b[i];

#if defined(AUDIODSP_SIMD_AVX2)
	__m256d sum0 = _mm256_setzero_pd();
	__m256d sum1 = _mm256_setzero_pd();
	__m256d sum2 = _mm256_setzero_pd();
	__m256d sum3 = _mm256_setzero_pd();

	for (size_t i = 0; i < blocks; i += 16)
	{
		sum0 = _mm256_fmadd_pd(_mm256_loadu_pd(a + i), _mm256_loadu_pd(b + i), sum0);
		sum1 = _mm256_fmadd_pd(_mm256_loadu_pd(a + i + 4), _mm256_loadu_pd(b + i + 4), sum1);
		sum2 = _mm256_fmadd_pd(_mm256_loadu_pd(a + i + 8), _mm256_loadu_pd(b + i + 8), sum2);
		sum3 = _mm256_fmadd_pd(_mm256_loadu_pd(a + i + 12), _mm256_loadu_pd(b + i + 12), sum3);
	}

	__m256d sum = _mm256_add_pd(_mm256_add_pd(sum0, sum1), _mm256_add_pd(sum2, sum3));
	double lanes[2];

	_mm_storeu_pd(lanes, _mm_add_pd(_mm256_castpd256_pd128(sum), _mm256_extractf128_pd(sum, 1)));

	return (lanes[0] + lanes[1]) + tail;
#elif defined(AUDIODSP_SIMD_SSE2)
	__m128d sum0 = _mm_setzero_pd();
	__m128d sum1 = _mm_setzero_pd();
	__m128d sum2 = _mm_setzero_pd();
	__m128d sum3 = _mm_setzero_pd();

	for (size_t i = 0; i < blocks; i += 8)
	{
		sum0 = _mm_add_pd(sum0, _mm_mul_pd(_mm_loadu_pd(a + i), _mm_loadu_pd(b + i)));
		sum1 = _mm_add_pd(sum1, _mm_mul_pd(_mm_loadu_pd(a + i + 2), _mm_loadu_pd(b + i + 2)));
		sum2 = _mm_add_pd(sum2, _mm_mul_pd(_mm_loadu_pd(a + i + 4), _mm_loadu_pd(b + i + 4)));
		sum3 = _mm_add_pd(sum3, _mm_mul_pd(_mm_loadu_pd(a + i + 6), _mm_loadu_pd(b + i + 6)));
	}

	double lanes[2];

	_mm_storeu_pd(lanes, _mm_add_pd(_mm_add_pd(sum0, sum1), _mm_add_pd(sum2, sum3)));

	return (lanes[0] + lanes[1]) + tail;
#elif defined(AUDIODSP_SIMD_NEON_DOUBLE)
	float64x2_t sum0 = vdupq_n_f64(0);
	float64x2_t sum1 = vdupq_n_f64(0);
	float64x2_t sum2 = vdupq_n_f64(0);
	float64x2_t sum3 = vdupq_n_f64(0);

	for (size_t i = 0; i < blocks; i += 8)
	{
		sum0 = vaddq_f64(sum0, vmulq_f64(vld1q_f64(a + i), vld1q_f64(b + i)));
		sum1 = vaddq_f64(sum1, vmulq_f64(vld1q_f64(a + i + 2), vld1q_f64(b + i + 2)));
		sum2 = vaddq_f64(sum2, vmulq_f64(vld1q_f64(a + i + 4), vld1q_f64(b + i + 4)));
		sum3 = vaddq_f64(sum3, vmulq_f64(vld1q_f64(a + i + 6), vld1q_f64(b + i + 6)));
	}

	return vaddvq_f64(vaddq_f64(vaddq_f64(sum0, sum1), vaddq_f64(sum2, sum3))) + tail;
#else
	double sums[8] = {};

	for (size_t i = 0; i < blocks; i += 8)
	{
		for (size_t k = 0; k < 8; k++)
			sums[k] += a[i + k] * b[i + k];
	}

	return (((sums[0] + sums[1]) + (sums[2] + sums[3])) + ((sums[4] + sums[5]) + (sums[6] + sums[7]))) + tail;
#endif
}

}
