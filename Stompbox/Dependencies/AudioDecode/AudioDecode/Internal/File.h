#pragma once

// A file opened for reading, for the codecs' read callbacks, or created for writing. Opens by the full Unicode path on
// Windows too (the C library's fopen takes the ANSI code page there).

#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <filesystem>
#include <string>

namespace AudioDecode::Internal
{

enum class FileMode
{
	Read,
	Write		// Creates the file, or empties it if it exists
};

class File
{
public:
	// Throws DecodeError if the file can't be opened for reading, WriteError if it can't be created
	explicit File(const std::filesystem::path& path, FileMode mode = FileMode::Read);
	~File();

	File(const File&) = delete;
	File& operator=(const File&) = delete;

	const std::filesystem::path& GetPath() const
	{
		return path;
	}

	// Reads up to size bytes and returns how many it read (fewer at the end of the file)
	size_t Read(void* buffer, size_t size);

	// origin is SEEK_SET, SEEK_CUR or SEEK_END; returns false if it fails
	bool Seek(int64_t offset, int origin);

	// The position, or -1 if it fails
	int64_t Tell();

	// Writes size bytes and returns how many it wrote (fewer if it fails)
	size_t Write(const void* data, size_t size);

	// Closes the file now, and returns false if anything written didn't reach it. The destructor closes it otherwise.
	bool Close();

private:
	std::filesystem::path path;
	FILE* file = nullptr;
};

// The path in UTF-8, for messages
std::string PathToUtf8(const std::filesystem::path& path);

}
