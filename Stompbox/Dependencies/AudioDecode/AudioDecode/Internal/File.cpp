#include "File.h"

#include "../Decoder.h"
#include "../WavWriter.h"

namespace AudioDecode::Internal
{

File::File(const std::filesystem::path& path, FileMode mode)
	: path(path)
{
	bool write = (mode == FileMode::Write);

#ifdef _WIN32
	file = _wfopen(path.c_str(), write ? L"wb" : L"rb");
#else
	file = fopen(path.c_str(), write ? "wb" : "rb");
#endif

	if (file != nullptr)
		return;

	if (write)
		throw WriteError("Can't create " + PathToUtf8(path));

	throw DecodeError("Can't open " + PathToUtf8(path));
}

File::~File()
{
	if (file != nullptr)
		fclose(file);
}

size_t File::Read(void* buffer, size_t size)
{
	return fread(buffer, 1, size, file);
}

bool File::Seek(int64_t offset, int origin)
{
#ifdef _WIN32
	return _fseeki64(file, offset, origin) == 0;
#else
	return fseeko(file, (off_t)offset, origin) == 0;
#endif
}

int64_t File::Tell()
{
#ifdef _WIN32
	return _ftelli64(file);
#else
	return ftello(file);
#endif
}

size_t File::Write(const void* data, size_t size)
{
	return fwrite(data, 1, size, file);
}

bool File::Close()
{
	bool ok = (ferror(file) == 0);

	// fclose flushes what's still buffered, so it can fail too
	ok &= (fclose(file) == 0);

	file = nullptr;

	return ok;
}

std::string PathToUtf8(const std::filesystem::path& path)
{
	std::u8string utf8 = path.u8string();

	return std::string(utf8.begin(), utf8.end());
}

}
