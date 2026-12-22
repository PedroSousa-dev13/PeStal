#pragma once

#include <concepts>

namespace AudioDsp
{

// The sample types the library's audio classes are instantiated for
template <typename T>
concept Sample = std::same_as<T, float> || std::same_as<T, double>;

}
