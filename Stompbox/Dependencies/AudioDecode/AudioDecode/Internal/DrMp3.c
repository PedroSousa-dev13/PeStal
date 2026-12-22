// dr_mp3's implementation (deps/dr_libs/dr_mp3.h, copied unchanged), built with the codecs. CMake defines
// DR_MP3_NO_STDIO (AudioDecode gives dr_mp3 its own file callbacks) and DR_MP3_FLOAT_OUTPUT (float decoding, not
// through 16-bit integers) for it and for Mp3Decoder.cpp.

#define DR_MP3_IMPLEMENTATION

#include "dr_mp3.h"
