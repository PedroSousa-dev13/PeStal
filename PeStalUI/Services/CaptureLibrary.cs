using System.IO;

namespace PeStalUI.Services;

/// <summary>
/// DuFFuL parity (G2/G13): the user's NAM captures, shown as a simple library. The engine scans its own NAM
/// folder, so imported captures are copied there; the PeStal captures folder keeps the user-facing originals.
/// </summary>
public static class CaptureLibrary
{
    public static string PeStalFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PeStal", "Captures");

    public static string EngineFolder(EngineService engine) => Path.Combine(engine.Client.PluginPath, "NAM");

    static readonly string[] Extensions = { ".nam", ".json", ".aidax" };

    public static IReadOnlyList<string> Scan(EngineService engine)
    {
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

        foreach (string folder in new[] { EngineFolder(engine), PeStalFolder })
        {
            if (!Directory.Exists(folder)) continue;

            foreach (string file in Directory.GetFiles(folder))
                if (!AssetImport.IsPedalModel(file) && Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    paths.Add(file);
        }

        return paths.DistinctBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Copies a user-selected capture into both folders; returns the engine-visible path.</summary>
    public static string Import(EngineService engine, string source)
    {
        if (!File.Exists(source)) return source;

        string name = Path.GetFileName(source);

        try
        {
            Directory.CreateDirectory(PeStalFolder);
            string userCopy = Path.Combine(PeStalFolder, name);
            if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(userCopy), StringComparison.OrdinalIgnoreCase)
                && !File.Exists(userCopy))
                File.Copy(source, userCopy);

            Directory.CreateDirectory(EngineFolder(engine));
            string engineCopy = Path.Combine(EngineFolder(engine), name);
            if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(engineCopy), StringComparison.OrdinalIgnoreCase)
                && !File.Exists(engineCopy))
                File.Copy(source, engineCopy);

            engine.RescanFiles("NAM");
            return engineCopy;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Capture import: " + e.Message);
            return source;
        }
    }
}