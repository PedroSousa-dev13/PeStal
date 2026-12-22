cmake_minimum_required(VERSION 3.15)

# One version for the library, the C API and the NuGet package: <Version> in the C# project (0.1.0, or 0.1.0-preview.1).
# CMake's project version takes the numbers; AUDIODECODE_VERSION, which the C API reports, the whole of it.
file(READ ${CMAKE_CURRENT_SOURCE_DIR}/CSharp/AudioDecode/AudioDecode.csproj AUDIODECODE_CSPROJ)
string(REGEX MATCH "<Version>([^<]+)</Version>" AUDIODECODE_VERSION_MATCH "${AUDIODECODE_CSPROJ}")
set(AUDIODECODE_VERSION ${CMAKE_MATCH_1})

if(NOT AUDIODECODE_VERSION MATCHES "^([0-9]+\\.[0-9]+\\.[0-9]+)")
	message(FATAL_ERROR "No <Version> like 0.1.0 in CSharp/AudioDecode/AudioDecode.csproj")
endif()

set(AUDIODECODE_VERSION_NUMBERS ${CMAKE_MATCH_1})

# macOS: the oldest version the library runs on, 11.0 (as AudioDsp's; std::filesystem needs 10.15 or newer); without it
# it'd need the build machine's. Before project(), which reads it. Only when built on its own: a project that includes
# AudioDecode chooses its own.
if(CMAKE_SOURCE_DIR STREQUAL CMAKE_CURRENT_SOURCE_DIR AND NOT DEFINED CMAKE_OSX_DEPLOYMENT_TARGET)
	set(CMAKE_OSX_DEPLOYMENT_TARGET "11.0" CACHE STRING "Minimum macOS version")
endif()

project(AudioDecode VERSION ${AUDIODECODE_VERSION_NUMBERS} LANGUAGES C CXX)

# The C API (CAPI/) for C# and other languages: a shared library. On by default when AudioDecode is built on its own,
# off when another project includes it.
if(CMAKE_SOURCE_DIR STREQUAL PROJECT_SOURCE_DIR)
	set(AUDIODECODE_TOP_LEVEL ON)
else()
	set(AUDIODECODE_TOP_LEVEL OFF)
endif()

option(AUDIODECODE_BUILD_CAPI "Build the C API shared library" ${AUDIODECODE_TOP_LEVEL})

# Built on its own (the C API for C#, the NuGet package): the static MSVC runtime, so the DLL doesn't need the Visual C++
# redistributable (on Linux, CAPI/ links libstdc++ statically). Not when another project includes AudioDecode: its
# static library must match that project's runtime.
if(AUDIODECODE_TOP_LEVEL)
	set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

add_subdirectory(AudioDecode)

if(AUDIODECODE_BUILD_CAPI)
	add_subdirectory(CAPI)
endif()
