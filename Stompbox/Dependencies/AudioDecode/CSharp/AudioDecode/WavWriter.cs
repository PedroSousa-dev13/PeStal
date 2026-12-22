namespace AudioDecode
{
    /// <summary>
    /// The sample format of a written WAV file
    /// </summary>
    public enum WavSampleFormat
    {
        Int16 = 0,
        Int24 = 1,
        Float32 = 2
    }

    /// <summary>
    /// Saves float samples as WAV files
    /// </summary>
    public static unsafe class WavWriter
    {
        /// <summary>
        /// Writes samples, interleaved by frame (as AudioDecoder reads them), to a new WAV file, replacing any file
        /// already there.
        /// </summary>
        /// <remarks>
        /// Int16 and Int24 scale, round to the nearest step and clip, so samples read from a 16 or 24-bit WAV are written
        /// back exactly. Float32 keeps the samples as they are, past +-1.0 too. The file is a plain RIFF WAV, so its
        /// audio is at most 4 GB. A file that fails partway is deleted.
        /// </remarks>
        /// <exception cref="ArgumentException">A bad sample rate or channel count, or samples that aren't a whole number of frames</exception>
        /// <exception cref="IOException">The file can't be written, or would be over 4 GB</exception>
        public static void Write(string path, ReadOnlySpan<float> samples, int sampleRate, int channels, WavSampleFormat format)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);

            if ((samples.Length % channels) != 0)
                throw new ArgumentException("The sample count isn't a whole number of frames", nameof(samples));

            ulong frames = (ulong)(samples.Length / channels);

            fixed (float* samplesPointer = samples)
            {
                Native.Check(Native.audiodecode_write_wav(path, samplesPointer, frames, (nuint)channels, (uint)sampleRate, (int)format));
            }
        }
    }
}
