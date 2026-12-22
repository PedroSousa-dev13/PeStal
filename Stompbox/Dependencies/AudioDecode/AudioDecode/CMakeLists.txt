file(GLOB_RECURSE SOURCES *.cpp *.h)

# libogg, libvorbis, dr_wav and dr_mp3 (copied in deps/, see their README.md files), built into the library
set(OGG_DIR ${CMAKE_CURRENT_SOURCE_DIR}/../deps/libogg)
set(VORBIS_DIR ${CMAKE_CURRENT_SOURCE_DIR}/../deps/libvorbis)
set(DRLIBS_DIR ${CMAKE_CURRENT_SOURCE_DIR}/../deps/dr_libs)

set(OGG_SOURCES ${OGG_DIR}/src/bitwise.c ${OGG_DIR}/src/framing.c)
file(GLOB VORBIS_SOURCES ${VORBIS_DIR}/lib/*.c)
# dr_wav and dr_mp3 are single headers; their implementations are compiled in Internal/DrWav.c and DrMp3.c, with the
# codecs
set(DRLIBS_SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/Internal/DrWav.c ${DRLIBS_DIR}/dr_wav.h
	${CMAKE_CURRENT_SOURCE_DIR}/Internal/DrMp3.c ${DRLIBS_DIR}/dr_mp3.h)

set(CODEC_INCLUDES ${OGG_DIR}/include ${VORBIS_DIR}/include ${DRLIBS_DIR})

# dr_wav and dr_mp3 without their stdio functions: AudioDecode gives them file callbacks. dr_mp3 decodes to float, not
# through 16-bit integers.
set(CODEC_DEFINITIONS DR_WAV_NO_STDIO DR_MP3_NO_STDIO DR_MP3_FLOAT_OUTPUT)

# Hidden symbols: a shared library or plugin built with AudioDecode doesn't export its code or the codecs', which would
# clash with another copy loaded in the same process (plugins in a DAW). Keep it so.
function(audiodecode_set_properties name)
	set_target_properties(${name} PROPERTIES
		POSITION_INDEPENDENT_CODE ON
		C_VISIBILITY_PRESET hidden
		CXX_VISIBILITY_PRESET hidden
		VISIBILITY_INLINES_HIDDEN ON)

	# 64-bit file offsets on 32-bit POSIX systems
	target_compile_definitions(${name} PRIVATE _FILE_OFFSET_BITS=64)

	if(MSVC)
		target_compile_definitions(${name} PRIVATE _CRT_SECURE_NO_WARNINGS)
	endif()
endfunction()

# The codecs, a target of their own: they're copied unchanged, so their warnings aren't ours to fix
add_library(AudioDecodeCodecs OBJECT ${OGG_SOURCES} ${VORBIS_SOURCES} ${DRLIBS_SOURCES})

target_include_directories(AudioDecodeCodecs PRIVATE ${CODEC_INCLUDES})
target_compile_definitions(AudioDecodeCodecs PRIVATE ${CODEC_DEFINITIONS})
target_compile_options(AudioDecodeCodecs PRIVATE $<IF:$<C_COMPILER_ID:MSVC>,/W0,-w>)

audiodecode_set_properties(AudioDecodeCodecs)

add_library(AudioDecode STATIC ${SOURCES} $<TARGET_OBJECTS:AudioDecodeCodecs>)

target_compile_features(AudioDecode PUBLIC cxx_std_20)
# Consumers include with the folder: #include "AudioDecode/Decoder.h"
target_include_directories(AudioDecode PUBLIC ${CMAKE_CURRENT_SOURCE_DIR}/..)

# The codecs' headers stay private: nothing in AudioDecode's own headers includes them
target_include_directories(AudioDecode PRIVATE ${CODEC_INCLUDES})
# vorbisfile.h's static callbacks unused (AudioDecode passes its own)
target_compile_definitions(AudioDecode PRIVATE OV_EXCLUDE_STATIC_CALLBACKS ${CODEC_DEFINITIONS})

audiodecode_set_properties(AudioDecode)

if(UNIX)
	target_link_libraries(AudioDecode PUBLIC m)
endif()

source_group(TREE ${CMAKE_CURRENT_SOURCE_DIR} FILES ${SOURCES})
source_group(libogg FILES ${OGG_SOURCES})
source_group(libvorbis FILES ${VORBIS_SOURCES})
source_group(dr_libs FILES ${DRLIBS_SOURCES})
