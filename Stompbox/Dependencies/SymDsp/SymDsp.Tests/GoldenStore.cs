using System.Runtime.CompilerServices;

namespace SymDsp.Tests;

/// <summary>
/// Reference outputs stored as raw little-endian float32 files in SymDsp.Tests/Golden.
/// Run the tests with SYMDSP_UPDATE_GOLDEN=1 to write them from the current JIT output.
/// </summary>
public static class GoldenStore
{
    public static bool UpdateMode => Environment.GetEnvironmentVariable("SYMDSP_UPDATE_GOLDEN") == "1";

    public static string Directory { get; } = Path.Combine(SourceDirectory(), "Golden");

    public static string PathFor(string caseName, string signalName) =>
        Path.Combine(Directory, $"{caseName}.{signalName}.f32");

    public static float[]? TryLoad(string caseName, string signalName)
    {
        string path = PathFor(caseName, signalName);

        return File.Exists(path) ? ReadSamples(path) : null;
    }

    public static void Save(string caseName, string signalName, float[] samples)
    {
        System.IO.Directory.CreateDirectory(Directory);

        WriteSamples(PathFor(caseName, signalName), samples);
    }

    public static float[] ReadSamples(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        var samples = new float[bytes.Length / sizeof(float)];

        for (int i = 0; i < samples.Length; i++)
            samples[i] = BitConverter.ToSingle(LittleEndian(bytes, i * sizeof(float)));

        return samples;
    }

    public static void WriteSamples(string path, float[] samples)
    {
        var bytes = new byte[samples.Length * sizeof(float)];

        for (int i = 0; i < samples.Length; i++)
        {
            byte[] sample = BitConverter.GetBytes(samples[i]);

            if (!BitConverter.IsLittleEndian)
                Array.Reverse(sample);

            sample.CopyTo(bytes, i * sizeof(float));
        }

        File.WriteAllBytes(path, bytes);
    }

    private static byte[] LittleEndian(byte[] bytes, int offset)
    {
        byte[] sample = bytes[offset..(offset + sizeof(float))];

        if (!BitConverter.IsLittleEndian)
            Array.Reverse(sample);

        return sample;
    }

    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
