// A quick check that the C# wrapper loads the right native library and that it works: detects a 440 Hz tone. CI runs
// it on every platform against the CMake build (this project) and against the NuGet package (package.yml's smoke job
// builds this file in a consumer project). Run it with AUDIODSP_FORCE_BASELINE=1 to check the baseline build too.
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using AudioDsp;

const double rate = 48000;
const int windowSize = 4096;

float[] window = new float[windowSize];

for (int i = 0; i < windowSize; i++)
    window[i] = (float)Math.Sin(2 * Math.PI * 440 * i / rate);

using var detector = new PitchDetector<float>();

detector.Init(rate, windowSize);

float pitch = detector.DetectPitch(window);

Console.WriteLine($"AudioDsp {AudioDspLibrary.Version}, {AudioDspLibrary.LoadedLibrary} ({AudioDspLibrary.InstructionSet}): {pitch:F2} Hz");

// The build the wrapper should have chosen
bool forced = Environment.GetEnvironmentVariable(AudioDspLibrary.ForceBaselineVariable) == "1";
bool avx2 = !forced && (RuntimeInformation.ProcessArchitecture == Architecture.X64) && Avx2.IsSupported && Fma.IsSupported;
string expected = avx2 ? AudioDspLibrary.Avx2Name : AudioDspLibrary.BaselineName;

if (AudioDspLibrary.LoadedLibrary != expected)
{
    Console.WriteLine($"expected {expected}");

    return 1;
}

if (Math.Abs(pitch - 440) > 1)
{
    Console.WriteLine("expected 440 Hz");

    return 1;
}

return 0;
