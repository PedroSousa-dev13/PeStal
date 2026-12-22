namespace AudioDecode
{
    /// <summary>
    /// The format of a decoded file
    /// </summary>
    public enum AudioFormat
    {
        Vorbis = 0,
        Wav = 1,
        Mp3 = 2
    }

    /// <summary>
    /// A file that can't be decoded: missing, unreadable, not a supported format, or damaged. The message names the file
    /// and says why.
    /// </summary>
    public class DecodeException : IOException
    {
        public DecodeException(string message) :
            base(message)
        {
        }
    }

    /// <summary>
    /// Reads an audio file as 32-bit float samples, interleaved by frame (for stereo: left, right, left, right ...).
    /// The format comes from the file's first bytes, not its name. Supported: Ogg Vorbis, WAV, MP3 (gapless).
    /// </summary>
    /// <remarks>
    /// The sample rate, channel count and exact length are known as soon as the file is open. Samples aren't clipped: a
    /// loud lossy file decodes to peaks past +-1.0. Channels are in the file's own order. A decoder holds its file open
    /// until it's disposed, and is used from one thread at a time.
    /// </remarks>
    public unsafe class AudioDecoder : IDisposable
    {
        readonly NativeHandle handle;

        /// <summary>
        /// Opens a file and reads its header
        /// </summary>
        /// <exception cref="DecodeException">The file can't be decoded</exception>
        public AudioDecoder(string path)
        {
            ArgumentNullException.ThrowIfNull(path);

            Native.Check(Native.audiodecode_open(path, out nint decoder));

            handle = new NativeHandle(decoder, Native.audiodecode_close);

            Format = (AudioFormat)Native.audiodecode_get_format(handle);
            SampleRate = (int)Native.audiodecode_get_sample_rate(handle);
            Channels = (int)Native.audiodecode_get_num_channels(handle);
            NumFrames = (long)Native.audiodecode_get_num_frames(handle);
        }

        /// <summary>
        /// The native library's version
        /// </summary>
        public static string LibraryVersion => Native.GetString(Native.audiodecode_get_version());

        public AudioFormat Format { get; }

        public int SampleRate { get; }

        public int Channels { get; }

        /// <summary>
        /// The length in frames, exact
        /// </summary>
        public long NumFrames { get; }

        /// <summary>
        /// The length in seconds
        /// </summary>
        public double Duration => (double)NumFrames / SampleRate;

        /// <summary>
        /// The frame the next Read() starts at
        /// </summary>
        public long Position => (long)Native.audiodecode_get_position(handle);

        /// <summary>
        /// Reads up to output.Length / Channels frames of interleaved samples and returns how many it read: fewer only
        /// at the end of the file, then 0.
        /// </summary>
        /// <exception cref="DecodeException">The file turns out to be damaged</exception>
        public int Read(Span<float> output)
        {
            nuint frames = (nuint)(output.Length / Channels);
            nuint read;

            fixed (float* outputPointer = output)
            {
                Native.Check(Native.audiodecode_read(handle, outputPointer, frames, out read));
            }

            return (int)read;
        }

        /// <summary>
        /// Moves to a frame, 0 to NumFrames
        /// </summary>
        public void Seek(long frame)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(frame);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(frame, NumFrames);

            Native.Check(Native.audiodecode_seek(handle, (ulong)frame));
        }

        /// <summary>
        /// Frees the decoder and closes the file
        /// </summary>
        public void Dispose()
        {
            handle.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
