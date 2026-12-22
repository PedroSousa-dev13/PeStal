namespace SymDsp.Tests;

public record TestSignal(string Name, float[] Samples);

/// <summary>
/// Deterministic test inputs. Noise uses its own LCG so it doesn't depend on System.Random's algorithm.
/// </summary>
public static class TestSignals
{
    public const double SampleRate = 48000.0;

    public static readonly TestSignal Impulse = new("impulse", MakeImpulse(256));
    public static readonly TestSignal Step = new("step", MakeStep(256));
    public static readonly TestSignal Noise = new("noise", MakeNoise(2048, seed: 12345, amplitude: 0.5));
    public static readonly TestSignal Burst = new("burst", MakeBurst());

    public static readonly IReadOnlyList<TestSignal> All = [Impulse, Step, Noise, Burst];

    public static TestSignal Get(string name) => All.Single(s => s.Name == name);

    private static float[] MakeImpulse(int length)
    {
        var samples = new float[length];
        samples[0] = 1.0f;

        return samples;
    }

    private static float[] MakeStep(int length)
    {
        var samples = new float[length];
        Array.Fill(samples, 1.0f);

        return samples;
    }

    private static float[] MakeNoise(int length, uint seed, double amplitude)
    {
        var samples = new float[length];
        uint state = seed;

        for (int i = 0; i < length; i++)
        {
            state = (state * 1664525u) + 1013904223u;

            double unit = (state >> 8) / (double)(1u << 24);   // [0, 1)
            samples[i] = (float)(amplitude * ((2.0 * unit) - 1.0));
        }

        return samples;
    }

    /// <summary>
    /// Loud tone, then a quiet tone well below gate thresholds, then loud again. Exercises attack,
    /// release and hold in the dynamics blocks.
    /// </summary>
    private static float[] MakeBurst()
    {
        const int loud = 2048;
        const int quiet = 4096;

        var samples = new float[loud + quiet + loud];

        for (int i = 0; i < samples.Length; i++)
        {
            double amplitude = (i < loud || i >= loud + quiet) ? 0.5 : 0.0005;
            samples[i] = (float)(amplitude * Math.Sin(2.0 * Math.PI * 440.0 * i / SampleRate));
        }

        return samples;
    }
}
