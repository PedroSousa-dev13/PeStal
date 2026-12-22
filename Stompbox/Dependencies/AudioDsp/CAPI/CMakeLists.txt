# The C API as a shared library, built against one of the static libraries. The libraries land in bin/ under the build
# folder (bin/<config>/ with multi-config generators such as Visual Studio), where the C# project looks for them.
function(audiodsp_add_capi name library)
	add_library(${name} SHARED AudioDspCAPI.cpp AudioDspCAPI.h)

	target_link_libraries(${name} PRIVATE ${library})
	target_compile_definitions(${name} PRIVATE AUDIODSP_CAPI_EXPORTS AUDIODSP_VERSION="${AUDIODSP_VERSION}")
	target_include_directories(${name} PUBLIC ${CMAKE_CURRENT_SOURCE_DIR})

	set_target_properties(${name} PROPERTIES
		CXX_VISIBILITY_PRESET hidden
		VISIBILITY_INLINES_HIDDEN ON
		RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin
		LIBRARY_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin)

	# Linux: export the audiodsp_ functions and nothing else (audiodsp-capi.map), not even the standard library's template
	# instances hidden visibility leaves out. Windows exports only what's marked AUDIODSP_CAPI. The C++ runtime is linked
	# in (on Windows, the static MSVC runtime: the root CMakeLists), so the Linux library needs only glibc.
	if(CMAKE_SYSTEM_NAME STREQUAL "Linux")
		set(map ${CMAKE_CURRENT_SOURCE_DIR}/audiodsp-capi.map)

		target_link_options(${name} PRIVATE "LINKER:--version-script=${map}" -static-libstdc++ -static-libgcc)
		set_property(TARGET ${name} APPEND PROPERTY LINK_DEPENDS ${map})
	endif()

	# macOS: the same, from audiodsp-capi.exports (C names carry a leading underscore there). The C++ runtime is the
	# system's libc++, part of the OS, so nothing is linked in.
	if(APPLE)
		set(exports ${CMAKE_CURRENT_SOURCE_DIR}/audiodsp-capi.exports)

		target_link_options(${name} PRIVATE "LINKER:-exported_symbols_list,${exports}")
		set_property(TARGET ${name} APPEND PROPERTY LINK_DEPENDS ${exports})
	endif()
endfunction()

audiodsp_add_capi(audiodsp-capi AudioDsp)

if(TARGET AudioDsp-avx2)
	audiodsp_add_capi(audiodsp-capi-avx2 AudioDsp-avx2)
endif()
