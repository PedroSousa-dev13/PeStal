#pragma once

// The decoders, one per format. Each takes an open file positioned at its start and reads its header; they throw
// DecodeError.

#include <memory>

#include "../Decoder.h"
#include "File.h"

namespace AudioDecode::Internal
{

std::unique_ptr<Decoder> OpenVorbis(std::unique_ptr<File> file);
std::unique_ptr<Decoder> OpenWav(std::unique_ptr<File> file);
std::unique_ptr<Decoder> OpenMp3(std::unique_ptr<File> file);

}
