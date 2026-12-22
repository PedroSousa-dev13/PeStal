using System.Collections.Concurrent;
using System.Diagnostics;

namespace SymDsp.Tests;

/// <summary>
/// Compiles a generated C++ header together with a small driver program, then runs it on a signal.
///
/// On Windows it finds MSVC with vswhere and captures the vcvars64 environment once. Elsewhere it uses
/// $CXX, or c++. Set SYMDSP_SKIP_CPP=1 to turn C++ tests off.
/// </summary>
public class CppToolchain
{
    private const string DriverSource = """
        #include <algorithm>
        #include <cstdio>
        #include <cstdlib>
        #include <vector>
        #include "Effect.h"

        // A template, so only the branch for the effect's output count is compiled. Output k of a multi-output
        // effect goes to out + k * stride.
        template <typename TEffect>
        void ProcessBlock(TEffect& effect, const float* in, float* out, size_t stride, int count)
        {
            if constexpr (TEffect::NumOutputs == 1)
            {
                effect.Process(in, out, count);
            }
            else
            {
                float* outs[TEffect::NumOutputs];

                for (int k = 0; k < TEffect::NumOutputs; ++k)
                    outs[k] = out + k * stride;

                effect.Process(in, outs, count);
            }
        }

        // usage: driver <in.f32> <out.f32> <blockSize> <sampleRate> [index=value ...]
        int main(int argc, char** argv)
        {
            if (argc < 5)
                return 2;

            std::FILE* inFile = std::fopen(argv[1], "rb");
            if (!inFile)
                return 3;

            std::fseek(inFile, 0, SEEK_END);
            long bytes = std::ftell(inFile);
            std::fseek(inFile, 0, SEEK_SET);

            std::vector<float> input(static_cast<size_t>(bytes) / sizeof(float));
            size_t numRead = std::fread(input.data(), sizeof(float), input.size(), inFile);
            std::fclose(inFile);

            if (numRead != input.size())
                return 4;

            int blockSize = std::atoi(argv[3]);
            double sampleRate = std::strtod(argv[4], nullptr);

            Effect effect;
            effect.Prepare(sampleRate);

            for (int a = 5; a < argc; ++a)
            {
                char* separator = nullptr;
                long index = std::strtol(argv[a], &separator, 10);

                effect.SetParameter(static_cast<int>(index), std::strtod(separator + 1, nullptr));
            }

            // Several outputs are written one after another: output k starts at k * input.size().
            std::vector<float> output(input.size() * Effect::NumOutputs);

            for (size_t start = 0; start < input.size(); start += static_cast<size_t>(blockSize))
            {
                int count = static_cast<int>(std::min(static_cast<size_t>(blockSize), input.size() - start));

                ProcessBlock(effect, input.data() + start, output.data() + start, input.size(), count);
            }

            std::FILE* outFile = std::fopen(argv[2], "wb");
            if (!outFile)
                return 5;

            std::fwrite(output.data(), sizeof(float), output.size(), outFile);
            std::fclose(outFile);

            const SymDsp::ParameterInfo* info = Effect::GetParameterInfo();

            for (int p = 0; p < Effect::NumParameters; ++p)
            {
                if (info[p].IsOutput)
                    std::printf("output %d %.17g\n", p, effect.GetParameter(p));
            }

            return 0;
        }
        """;

    private static readonly Lazy<CppToolchain?> _instance = new(Find);

    private readonly string _compiler;
    private readonly bool _isMsvc;
    private readonly IReadOnlyDictionary<string, string>? _environment;
    private readonly string _workRoot;
    private readonly ConcurrentDictionary<string, Lazy<string>> _drivers = new();

    private CppToolchain(string compiler, bool isMsvc, IReadOnlyDictionary<string, string>? environment)
    {
        _compiler = compiler;
        _isMsvc = isMsvc;
        _environment = environment;

        _workRoot = Path.Combine(Path.GetTempPath(), "SymDspTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workRoot);
    }

    /// <summary>The toolchain for this machine, or null when none is available.</summary>
    public static CppToolchain? Instance => _instance.Value;

    public static string UnavailableReason { get; private set; } = "";

    /// <summary>Compiles the case's driver once per test run and returns the executable path.</summary>
    public string GetDriver(EffectCase effectCase, DspPrecision precision) =>
        _drivers.GetOrAdd(
            $"{effectCase.Name}.{precision}",
            key => new Lazy<string>(() => BuildDriver(effectCase, precision, key))).Value;

    public float[] RunDriver(
        string exePath,
        float[] input,
        int blockSize,
        double sampleRate,
        IEnumerable<string> parameterArgs) =>
        RunDriverWithOutputParams(exePath, input, blockSize, sampleRate, parameterArgs).Output;

    /// <summary>Runs the driver; OutputParams are the output parameters after the last block, by index.</summary>
    public (float[] Output, IReadOnlyDictionary<int, double> OutputParams) RunDriverWithOutputParams(
        string exePath,
        float[] input,
        int blockSize,
        double sampleRate,
        IEnumerable<string> parameterArgs)
    {
        string runDir = Path.Combine(_workRoot, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(runDir);

        string inPath = Path.Combine(runDir, "in.f32");
        string outPath = Path.Combine(runDir, "out.f32");

        GoldenStore.WriteSamples(inPath, input);

        string[] args =
        [
            inPath,
            outPath,
            blockSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
            sampleRate.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            .. parameterArgs,
        ];

        var (exitCode, log) = Run(exePath, args, runDir, environment: null);

        if (exitCode != 0)
            throw new InvalidOperationException($"C++ driver exited with {exitCode}:\n{log}");

        var output = GoldenStore.ReadSamples(outPath);

        var outputParams = log
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.StartsWith("output ", StringComparison.Ordinal))
            .Select(l => l.Split(' '))
            .ToDictionary(
                f => int.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture),
                f => double.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture));

        Directory.Delete(runDir, recursive: true);

        return (output, outputParams);
    }

    private string BuildDriver(EffectCase effectCase, DspPrecision precision, string dirName)
    {
        string dir = Path.Combine(_workRoot, dirName);
        Directory.CreateDirectory(dir);

        File.WriteAllText(Path.Combine(dir, "Effect.h"), effectCase.CompileCpp("Effect", precision));
        File.WriteAllText(Path.Combine(dir, DspCompiler.CppSupportHeaderName), DspCompiler.CppSupportHeader());
        File.WriteAllText(Path.Combine(dir, "driver.cpp"), DriverSource);

        string exePath = Path.Combine(dir, OperatingSystem.IsWindows() ? "driver.exe" : "driver");

        string[] args = _isMsvc
            ? ["/nologo", "/std:c++20", "/O2", "/EHsc", "/W3", "driver.cpp", "/Fe:" + exePath]
            : ["-std=c++20", "-O2", "driver.cpp", "-o", exePath];

        var (exitCode, log) = Run(_compiler, args, dir, _environment);

        if (exitCode != 0)
            throw new InvalidOperationException($"C++ compile failed for '{effectCase.Name}' (see {dir}):\n{log}");

        return exePath;
    }

    private static CppToolchain? Find()
    {
        if (Environment.GetEnvironmentVariable("SYMDSP_SKIP_CPP") == "1")
        {
            UnavailableReason = "SYMDSP_SKIP_CPP=1";
            return null;
        }

        try
        {
            return OperatingSystem.IsWindows() ? FindMsvc() : FindUnixCompiler();
        }
        catch (Exception e)
        {
            UnavailableReason = e.Message;
            return null;
        }
    }

    private static CppToolchain? FindMsvc()
    {
        string vswhere = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft Visual Studio", "Installer", "vswhere.exe");

        if (!File.Exists(vswhere))
        {
            UnavailableReason = "vswhere.exe not found";
            return null;
        }

        var (_, installPath) = Run(
            vswhere,
            ["-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
             "-property", "installationPath"],
            workingDir: null,
            environment: null);

        installPath = installPath.Trim();

        string vcvars = Path.Combine(installPath, "VC", "Auxiliary", "Build", "vcvars64.bat");

        if (installPath.Length == 0 || !File.Exists(vcvars))
        {
            UnavailableReason = "No Visual Studio install with C++ tools found";
            return null;
        }

        // Run vcvars once and keep the environment it sets up, instead of paying for it on every compile.
        var (exitCode, envDump) = Run(
            "cmd.exe",
            ["/d", "/s", "/c", $"\"\"{vcvars}\" >nul && set\""],
            workingDir: null,
            environment: null,
            rawArguments: true);

        if (exitCode != 0)
        {
            UnavailableReason = "vcvars64.bat failed";
            return null;
        }

        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in envDump.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = line.IndexOf('=');

            if (eq > 0)
                environment[line[..eq]] = line[(eq + 1)..];
        }

        string? clPath = environment.TryGetValue("PATH", out var path)
            ? path.Split(';').Select(d => Path.Combine(d, "cl.exe")).FirstOrDefault(File.Exists)
            : null;

        if (clPath is null)
        {
            UnavailableReason = "cl.exe not found after vcvars64.bat";
            return null;
        }

        return new CppToolchain(clPath, isMsvc: true, environment);
    }

    private static CppToolchain? FindUnixCompiler()
    {
        string compiler = Environment.GetEnvironmentVariable("CXX") is { Length: > 0 } cxx ? cxx : "c++";

        var (exitCode, _) = Run(compiler, ["--version"], workingDir: null, environment: null);

        if (exitCode != 0)
        {
            UnavailableReason = $"'{compiler} --version' failed";
            return null;
        }

        return new CppToolchain(compiler, isMsvc: false, environment: null);
    }

    private static (int ExitCode, string Output) Run(
        string fileName,
        IEnumerable<string> args,
        string? workingDir,
        IReadOnlyDictionary<string, string>? environment,
        bool rawArguments = false)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        if (workingDir is not null)
            psi.WorkingDirectory = workingDir;

        // cmd.exe needs its /c argument passed through untouched; everything else uses normal quoting.
        if (rawArguments)
            psi.Arguments = string.Join(' ', args);
        else
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

        if (environment is not null)
        {
            psi.Environment.Clear();

            foreach (var (key, value) in environment)
                psi.Environment[key] = value;
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Could not start '{fileName}'.");

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        process.WaitForExit();

        return (process.ExitCode, stdout.Result + stderr.Result);
    }
}

/// <summary>A [Fact] that's skipped when no C++ toolchain is available.</summary>
public class CppFactAttribute : FactAttribute
{
    public CppFactAttribute()
    {
        if (CppToolchain.Instance is null)
            Skip = "No C++ toolchain: " + CppToolchain.UnavailableReason;
    }
}

/// <summary>A [Theory] that's skipped when no C++ toolchain is available.</summary>
public class CppTheoryAttribute : TheoryAttribute
{
    public CppTheoryAttribute()
    {
        if (CppToolchain.Instance is null)
            Skip = "No C++ toolchain: " + CppToolchain.UnavailableReason;
    }
}
