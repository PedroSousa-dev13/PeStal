file(GLOB_RECURSE SOURCES *.cpp *.h)

# pffft (copied in deps/pffft, see its README.md), built into the library
set(PFFFT_DIR ${CMAKE_CURRENT_SOURCE_DIR}/../deps/pffft)
set(PFFFT_SOURCES ${PFFFT_DIR}/pffft.c ${PFFFT_DIR}/pffft_double.c ${PFFFT_DIR}/pffft_common.c)

# A static build of the library: AudioDsp (what consumers link), and for the C API, one per instruction set
function(audiodsp_add_library name)
	add_library(${name} STATIC ${SOURCES} ${PFFFT_SOURCES})

	target_compile_features(${name} PUBLIC cxx_std_20)
	# Consumers include with the folder: #include "AudioDsp/PitchShifter.h"
	target_include_directories(${name} PUBLIC ${CMAKE_CURRENT_SOURCE_DIR}/..)

	target_include_directories(${name} PRIVATE ${PFFFT_DIR})
	target_compile_definitions(${name} PRIVATE PFFFT_STATIC_DEFINE _USE_MATH_DEFINES)

	# Worker's thread. Windows needs no library for it, and looking there prints confusing pthread "not found" messages.
	if(NOT WIN32)
		find_package(Threads REQUIRED)
		target_link_libraries(${name} PUBLIC Threads::Threads)
	endif()

	if(UNIX)
		target_link_libraries(${name} PUBLIC m)
	endif()

	# Hidden symbols: a shared library or plugin built with AudioDsp (the C API, Stompbox) doesn't export AudioDsp's code or
	# pffft's, which would clash with another copy loaded in the same process (plugins in a DAW). Keep it so.
	set_target_properties(${name} PROPERTIES
		POSITION_INDEPENDENT_CODE ON
		C_VISIBILITY_PRESET hidden
		CXX_VISIBILITY_PRESET hidden
		VISIBILITY_INLINES_HIDDEN ON)
endfunction()

audiodsp_add_library(AudioDsp)

# AVX2 and FMA, for the C API's second x64 build (PUBLIC: code built against it is compiled for the same CPUs)
if(AUDIODSP_BUILD_CAPI AND AUDIODSP_X64)
	audiodsp_add_library(AudioDsp-avx2)

	target_compile_options(AudioDsp-avx2 PUBLIC ${AUDIODSP_AVX2_OPTIONS})
endif()

source_group(TREE ${CMAKE_CURRENT_SOURCE_DIR} FILES ${SOURCES})
source_group(pffft FILES ${PFFFT_SOURCES})
