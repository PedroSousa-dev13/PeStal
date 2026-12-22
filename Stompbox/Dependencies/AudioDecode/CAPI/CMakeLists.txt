# The C API as a shared library. It lands in bin/ under the build folder (bin/<config>/ with multi-config generators such
# as Visual Studio), where the C# project looks for it.
add_library(audiodecode-capi SHARED AudioDecodeCAPI.cpp AudioDecodeCAPI.h)

target_link_libraries(audiodecode-capi PRIVATE AudioDecode)
target_compile_definitions(audiodecode-capi PRIVATE AUDIODECODE_CAPI_EXPORTS AUDIODECODE_VERSION="${AUDIODECODE_VERSION}")
target_include_directories(audiodecode-capi PUBLIC ${CMAKE_CURRENT_SOURCE_DIR})

set_target_properties(audiodecode-capi PROPERTIES
	CXX_VISIBILITY_PRESET hidden
	VISIBILITY_INLINES_HIDDEN ON
	RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin
	LIBRARY_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin)

# Linux: export the audiodecode_ functions and nothing else (audiodecode-capi.map), not even the standard library's
# template instances hidden visibility leaves out. Windows exports only what's marked AUDIODECODE_CAPI. The C++ runtime is
# linked in (on Windows, the static MSVC runtime: the root CMakeLists), so the library needs only glibc.
if(CMAKE_SYSTEM_NAME STREQUAL "Linux")
	set(map ${CMAKE_CURRENT_SOURCE_DIR}/audiodecode-capi.map)

	target_link_options(audiodecode-capi PRIVATE "LINKER:--version-script=${map}" -static-libstdc++ -static-libgcc)
	set_property(TARGET audiodecode-capi APPEND PROPERTY LINK_DEPENDS ${map})
endif()

# macOS: the same, from audiodecode-capi.exports (C names carry a leading underscore there). The C++ runtime is the
# system's libc++, part of the OS, so nothing is linked in.
if(APPLE)
	set(exports ${CMAKE_CURRENT_SOURCE_DIR}/audiodecode-capi.exports)

	target_link_options(audiodecode-capi PRIVATE "LINKER:-exported_symbols_list,${exports}")
	set_property(TARGET audiodecode-capi APPEND PROPERTY LINK_DEPENDS ${exports})
endif()
