// A quick check that the C# wrapper loads the native library and that it decodes and writes: tone.ogg and tone.mp3 (1 s,
// 44.1 kHz stereo, a 440 Hz sine at half scale on the left, silence on the right; made with ffmpeg's libvorbis and
// libmp3lame), a WAV this program writes by hand, WAVs written by WavWriter in each format and by WavFileWriter, and
// missing files. CI runs it on every platform against the CMake build (this project) and against the NuGet package
// (package.yml's smoke job builds this file in a consumer project, with the tones).
using AudioDecode;

int failures = 0;

void Check(bool ok, string what)
{
    if (!ok)
    {
        Console.WriteLine($"FAILED: {what}");

        failures++;
    }
}

Console.WriteLine($"AudioDecode {AudioDecoder.LibraryVersion}");

// A tone file: the header, the whole decode, then a seek. Returns the samples.
float[] CheckTone(string name, AudioFormat format)
{
    using var decoder = new AudioDecoder(Path.Combine(AppContext.BaseDirectory, name));

    Console.WriteLine($"{name}: {decoder.Format}, {decoder.SampleRate} Hz, {decoder.Channels} channels, {decoder.NumFrames} frames");

    Check(decoder.Format == format, $"{name} is {format}");
    Check(decoder.SampleRate == 44100, $"{name} is 44100 Hz");
    Check(decoder.Channels == 2, $"{name} is stereo");
    Check(decoder.NumFrames == 44100, $"{name} is 44100 frames");

    float[] samples = new float[(decoder.NumFrames + 1) * decoder.Channels];

    int frames = decoder.Read(samples);

    Check(frames == decoder.NumFrames, $"read all of {name} ({frames} frames)");
    Check(decoder.Read(samples) == 0, $"nothing past the end of {name}");

    // The left channel: rising zero crossings count the cycles; the level of a half-scale sine
    int crossings = 0;
    double leftSquares = 0;
    double rightSquares = 0;

    for (int i = 0; i < frames; i++)
    {
        float left = samples[i * 2];

        if ((i > 0) && (samples[(i - 1) * 2] < 0) && (left >= 0))
            crossings++;

        leftSquares += left * left;
        rightSquares += samples[(i * 2) + 1] * samples[(i * 2) + 1];
    }

    double leftRms = Math.Sqrt(leftSquares / frames);
    double rightRms = Math.Sqrt(rightSquares / frames);

    Console.WriteLine($"{name}: {crossings} cycles, left RMS {leftRms:F3}, right RMS {rightRms:F5}");

    Check(Math.Abs(crossings - 440) <= 2, $"440 cycles on the left of {name}");
    Check(Math.Abs(leftRms - (0.5 / Math.Sqrt(2))) < 0.02, $"a half-scale sine on the left of {name}");
    Check(rightRms < 0.001, $"silence on the right of {name}");

    // A seek gives the same samples as the whole decode
    float[] block = new float[1024 * 2];

    decoder.Seek(22050);

    Check(decoder.Position == 22050, $"the position after a seek in {name}");
    Check(decoder.Read(block) == 1024, $"a read after a seek in {name}");
    Check(block.AsSpan().SequenceEqual(samples.AsSpan(22050 * 2, block.Length)), $"the samples after a seek in {name}");

    return samples;
}

// Ogg Vorbis (libvorbis) and MP3 (LAME, gapless: exactly 44,100 frames only if its LAME tag's delay and padding are
// trimmed)
float[] ogg = CheckTone("tone.ogg", AudioFormat.Vorbis);

CheckTone("tone.mp3", AudioFormat.Mp3);

// WAV: 16-bit stereo, decoded exactly (dr_wav scales by 1/32768)
string wavPath = Path.Combine(Path.GetTempPath(), $"AudioDecode.SmokeTest-{Environment.ProcessId}.wav");

const int wavFrames = 1000;

short[] pcm = new short[wavFrames * 2];

for (int i = 0; i < pcm.Length; i++)
    pcm[i] = (short)((i * 37) - 30000);

using (var writer = new BinaryWriter(File.Create(wavPath)))
{
    writer.Write("RIFF"u8);
    writer.Write(36 + (pcm.Length * 2));
    writer.Write("WAVEfmt "u8);
    writer.Write(16);
    writer.Write((short)1);          // PCM
    writer.Write((short)2);          // channels
    writer.Write(48000);             // sample rate
    writer.Write(48000 * 4);         // bytes per second
    writer.Write((short)4);          // bytes per frame
    writer.Write((short)16);         // bits per sample
    writer.Write("data"u8);
    writer.Write(pcm.Length * 2);

    foreach (short sample in pcm)
        writer.Write(sample);
}

try
{
    using var decoder = new AudioDecoder(wavPath);

    Console.WriteLine($"WAV: {decoder.Format}, {decoder.SampleRate} Hz, {decoder.Channels} channels, {decoder.NumFrames} frames");

    Check((decoder.Format == AudioFormat.Wav) && (decoder.SampleRate == 48000) && (decoder.Channels == 2) && (decoder.NumFrames == wavFrames),
        "the WAV's header");

    float[] wav = new float[pcm.Length];

    Check(decoder.Read(wav) == wavFrames, "read all of the WAV");

    bool exact = true;

    for (int i = 0; i < pcm.Length; i++)
        exact &= wav[i] == (pcm[i] / 32768f);

    Check(exact, "the WAV's samples");
}
finally
{
    File.Delete(wavPath);
}

// WAV writing: each format read back. 16 and 24-bit samples already on the format's steps come back exactly, past +-1.0
// clipped; float exactly, tone.ogg's samples included.
float[] ReadBack(string path, WavSampleFormat format, int frames)
{
    using var decoder = new AudioDecoder(path);

    Check((decoder.Format == AudioFormat.Wav) && (decoder.SampleRate == 44100) && (decoder.Channels == 2) && (decoder.NumFrames == frames),
        $"the written {format} WAV's header");

    float[] samples = new float[frames * 2];

    Check(decoder.Read(samples) == frames, $"read all of the written {format} WAV");

    return samples;
}

void CheckWrite(WavSampleFormat format, float[] samples, float[] expected)
{
    try
    {
        WavWriter.Write(wavPath, samples, 44100, 2, format);

        Check(ReadBack(wavPath, format, samples.Length / 2).AsSpan().SequenceEqual(expected), $"the written {format} WAV's samples");
    }
    finally
    {
        File.Delete(wavPath);
    }
}

float[] steps16 = [0, 1 / 32768f, -1 / 32768f, 12345 / 32768f, 32767 / 32768f, -1, 1.5f, -1.5f];
float[] expected16 = [0, 1 / 32768f, -1 / 32768f, 12345 / 32768f, 32767 / 32768f, -1, 32767 / 32768f, -1];

float[] steps24 = [0, 1 / 8388608f, -1 / 8388608f, 1234567 / 8388608f, 8388607 / 8388608f, -1, 1.5f, -1.5f];
float[] expected24 = [0, 1 / 8388608f, -1 / 8388608f, 1234567 / 8388608f, 8388607 / 8388608f, -1, 8388607 / 8388608f, -1];

CheckWrite(WavSampleFormat.Int16, steps16, expected16);
CheckWrite(WavSampleFormat.Int24, steps24, expected24);
CheckWrite(WavSampleFormat.Float32, ogg[..(44100 * 2)], ogg[..(44100 * 2)]);

// WavFileWriter: the tone written in blocks makes the same file as WavWriter.Write() does in one go
string chunkedPath = Path.Combine(AppContext.BaseDirectory, "chunked.wav");

try
{
    float[] tone = ogg[..(44100 * 2)];

    using (var writer = new WavFileWriter(chunkedPath, 44100, 2, WavSampleFormat.Int24))
    {
        for (int frame = 0; frame < 44100; frame += 4000)
            writer.Write(tone.AsSpan(frame * 2, Math.Min(4000, 44100 - frame) * 2));

        Check(writer.NumFrames == 44100, "WavFileWriter counts its frames");

        writer.Close();
    }

    WavWriter.Write(wavPath, tone, 44100, 2, WavSampleFormat.Int24);

    Check(File.ReadAllBytes(chunkedPath).AsSpan().SequenceEqual(File.ReadAllBytes(wavPath)), "WavFileWriter's file is WavWriter.Write()'s");

    ReadBack(chunkedPath, WavSampleFormat.Int24, 44100);
}
finally
{
    File.Delete(chunkedPath);
    File.Delete(wavPath);
}

// A WAV that can't be written: in a folder that doesn't exist
try
{
    WavWriter.Write(Path.Combine(AppContext.BaseDirectory, "missing", "out.wav"), steps16, 44100, 2, WavSampleFormat.Int16);

    Check(false, "writing into a missing folder throws");
}
catch (IOException e)
{
    Check(e.Message.Contains("out.wav"), "the write error names the file");
}

// A missing file
try
{
    using var decoder = new AudioDecoder(Path.Combine(AppContext.BaseDirectory, "missing.ogg"));

    Check(false, "a missing file throws");
}
catch (DecodeException e)
{
    Console.WriteLine($"Missing file: {e.Message}");

    Check(e.Message.Contains("missing.ogg"), "the error names the file");
}

Console.WriteLine(failures == 0 ? "ok" : $"{failures} failed");

return (failures == 0) ? 0 : 1;
