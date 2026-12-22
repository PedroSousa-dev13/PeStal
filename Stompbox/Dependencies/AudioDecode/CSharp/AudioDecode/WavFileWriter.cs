namespace AudioDecode
{
    /// <summary>
    /// Writes a WAV file a block at a time: the same file WavWriter.Write() writes, for audio that comes in pieces
    /// </summary>
    /// <remarks>
    /// The header is brought up to date after every Write(), so the file is a valid WAV of what's been written so far
    /// even if the program stops before Close(). That costs a few seeks per Write(): write blocks of thousands of
    /// frames, not a few at a time. Disposing closes the file if Close() wasn't called, without throwing. Used from one
    /// thread at a time.
    /// </remarks>
    public unsafe class WavFileWriter : IDisposable
    {
        readonly NativeHandle handle;

        /// <summary>
        /// Creates the file, replacing any file already there
        /// </summary>
        /// <exception cref="ArgumentException">A bad sample rate or channel count</exception>
        /// <exception cref="IOException">The file can't be created</exception>
        public WavFileWriter(string path, int sampleRate, int channels, WavSampleFormat format)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);

            Native.Check(Native.audiodecode_wav_writer_open(path, (nuint)channels, (uint)sampleRate, (int)format, out nint writer));

            handle = new NativeHandle(writer, w => Native.audiodecode_wav_writer_close(w));

            SampleRate = sampleRate;
            Channels = channels;
        }

        public int SampleRate { get; }

        public int Channels { get; }

        /// <summary>
        /// The frames written so far
        /// </summary>
        public long NumFrames { get; private set; }

        /// <summary>
        /// Appends samples, interleaved by frame
        /// </summary>
        /// <exception cref="ArgumentException">Samples that aren't a whole number of frames</exception>
        /// <exception cref="ObjectDisposedException">The writer is closed</exception>
        /// <exception cref="IOException">
        /// The samples would take the file over 4 GB (nothing is written; the file is kept, still open), or they can't be
        /// written (the file is deleted, and further writes fail)
        /// </exception>
        public void Write(ReadOnlySpan<float> samples)
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);

            if ((samples.Length % Channels) != 0)
                throw new ArgumentException("The sample count isn't a whole number of frames", nameof(samples));

            int frames = samples.Length / Channels;

            fixed (float* samplesPointer = samples)
            {
                Native.Check(Native.audiodecode_wav_writer_write(handle, samplesPointer, (nuint)frames));
            }

            NumFrames += frames;
        }

        /// <summary>
        /// Finishes the file. Once closed, it does nothing.
        /// </summary>
        /// <exception cref="IOException">Something written didn't reach the file: it's deleted</exception>
        public void Close()
        {
            if (handle.IsClosed)
                return;

            nint writer = handle.DangerousGetHandle();

            handle.SetHandleAsInvalid();

            Native.Check(Native.audiodecode_wav_writer_close(writer));
        }

        public void Dispose()
        {
            handle.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
