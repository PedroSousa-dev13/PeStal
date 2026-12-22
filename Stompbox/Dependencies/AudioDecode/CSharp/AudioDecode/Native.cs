using System.Runtime.InteropServices;

namespace AudioDecode
{
    // The C API (CAPI/AudioDecodeCAPI.h). Handles are passed as NativeHandle.
    internal static unsafe partial class Native
    {
        internal const string Library = "audiodecode-capi";

        internal enum Result
        {
            Ok = 0,
            InvalidArgument = 1,
            OutOfMemory = 2,
            DecodeError = 3,
            Error = 4,
            WriteError = 5
        }

        internal static string GetString(nint text)
        {
            return Marshal.PtrToStringUTF8(text) ?? "";
        }

        // Throws for a failed call, with the library's reason
        internal static void Check(Result result)
        {
            if (result == Result.Ok)
                return;

            string message = GetString(audiodecode_get_last_error());

            throw result switch
            {
                Result.InvalidArgument => new ArgumentException(message),
                Result.OutOfMemory => new OutOfMemoryException(message),
                Result.DecodeError => new DecodeException(message),
                Result.WriteError => new IOException(message),
                _ => new InvalidOperationException(message)
            };
        }

        [LibraryImport(Library)]
        internal static partial nint audiodecode_get_version();

        [LibraryImport(Library)]
        internal static partial nint audiodecode_get_last_error();

        [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial Result audiodecode_open(string path, out nint decoder);

        [LibraryImport(Library)]
        internal static partial void audiodecode_close(nint decoder);

        [LibraryImport(Library)]
        internal static partial int audiodecode_get_format(NativeHandle decoder);

        [LibraryImport(Library)]
        internal static partial uint audiodecode_get_sample_rate(NativeHandle decoder);

        [LibraryImport(Library)]
        internal static partial nuint audiodecode_get_num_channels(NativeHandle decoder);

        [LibraryImport(Library)]
        internal static partial ulong audiodecode_get_num_frames(NativeHandle decoder);

        [LibraryImport(Library)]
        internal static partial ulong audiodecode_get_position(NativeHandle decoder);

        [LibraryImport(Library)]
        internal static partial Result audiodecode_read(NativeHandle decoder, float* output, nuint numFrames, out nuint framesRead);

        [LibraryImport(Library)]
        internal static partial Result audiodecode_seek(NativeHandle decoder, ulong frame);

        [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial Result audiodecode_write_wav(string path, float* samples, ulong numFrames, nuint numChannels, uint sampleRate, int format);

        [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial Result audiodecode_wav_writer_open(string path, nuint numChannels, uint sampleRate, int format, out nint writer);

        [LibraryImport(Library)]
        internal static partial Result audiodecode_wav_writer_write(NativeHandle writer, float* samples, nuint numFrames);

        [LibraryImport(Library)]
        internal static partial Result audiodecode_wav_writer_close(nint writer);
    }

    // A native object, destroyed when disposed (or finalized, if it never was)
    internal class NativeHandle : SafeHandle
    {
        readonly Action<nint> destroy;

        public NativeHandle() :
            base(0, true)
        {
            destroy = _ => { };
        }

        public NativeHandle(nint handle, Action<nint> destroy) :
            base(0, true)
        {
            SetHandle(handle);

            this.destroy = destroy;
        }

        public override bool IsInvalid => (handle == 0);

        protected override bool ReleaseHandle()
        {
            destroy(handle);

            return true;
        }
    }
}
