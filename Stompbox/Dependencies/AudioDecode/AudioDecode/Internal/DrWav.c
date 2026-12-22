// dr_wav's implementation (deps/dr_libs/dr_wav.h, copied unchanged), built with the codecs. CMake defines
// DR_WAV_NO_STDIO for it and for WavDecoder.cpp: AudioDecode gives dr_wav its own file callbacks.

#define DR_WAV_IMPLEMENTATION

#include "dr_wav.h"
