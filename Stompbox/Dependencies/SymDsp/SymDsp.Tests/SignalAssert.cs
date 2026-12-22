using System.Globalization;
using Xunit.Sdk;

namespace SymDsp.Tests;

public static class SignalAssert
{
    /// <summary>
    /// Every sample within tolerance * max(1, peak of expected). A relative-to-peak bound keeps small
    /// rounding differences (e.g. reordered math in a refactored backend) from failing a test, while still
    /// catching real changes in behavior.
    /// </summary>
    public static void Close(float[] expected, float[] actual, double tolerance, string context)
    {
        if (expected.Length != actual.Length)
            throw new XunitException($"{context}: length {actual.Length}, expected {expected.Length}.");

        double peak = 1.0;

        foreach (var sample in expected)
            peak = Math.Max(peak, Math.Abs(sample));

        double bound = tolerance * peak;

        int worstIndex = -1;
        double worstError = 0.0;

        for (int i = 0; i < expected.Length; i++)
        {
            // NaN anywhere is always a failure, even if both sides are NaN.
            double error = float.IsNaN(expected[i]) || float.IsNaN(actual[i])
                ? double.PositiveInfinity
                : Math.Abs((double)expected[i] - actual[i]);

            if (error > worstError)
            {
                worstError = error;
                worstIndex = i;
            }
        }

        if (worstError > bound)
        {
            throw new XunitException(string.Format(
                CultureInfo.InvariantCulture,
                "{0}: max error {1:G6} at sample {2} (expected {3:G9}, actual {4:G9}); allowed {5:G3}.\n" +
                "  expected[0..8]: {6}\n  actual[0..8]:   {7}",
                context, worstError, worstIndex, expected[worstIndex], actual[worstIndex], bound,
                Head(expected), Head(actual)));
        }
    }

    private static string Head(float[] samples) =>
        string.Join(", ", samples.Take(8).Select(s => s.ToString("G6", CultureInfo.InvariantCulture)));
}
