using System.IO;
using System.Text.Json;
using System.IO.Compression;

namespace PeStalUI.Services;

/// <summary>
/// Imports files the user downloaded (a NAM capture, a cabinet IR or a convolution reverb IR) into the
/// engine's file-parameter folders. The engine lists files by name from the client's data path (/NAM,
/// /Cabinets, /Reverb), so a file only becomes selectable once it has been copied there and the folder
/// rescanned. A same-name file is reused instead of overwritten, and a user-facing copy lives under
/// %APPDATA%/PeStal for the library windows.
/// </summary>
public static class AssetImport
{
    public const string PedalPrefix = "PeStalFX-";
    public static bool IsPedalModel(string value) =>
        Path.GetFileName(value).StartsWith(PedalPrefix, StringComparison.OrdinalIgnoreCase);

    internal static bool ValidPedal(Stream stream, string extension)
    {
        if (extension == ".wav")
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
            string Tag() => System.Text.Encoding.ASCII.GetString(r.ReadBytes(4));
            if (stream.Length < 44 || Tag() != "RIFF") return false;
            long end = r.ReadUInt32() + 8L;
            if (end > stream.Length || Tag() != "WAVE") return false;
            int frame = 0;
            while (stream.Position + 8 <= end)
            {
                string chunk = Tag();
                uint bytes = r.ReadUInt32();
                long next = stream.Position + bytes;
                if (next > end) return false;
                if (chunk == "fmt " && bytes >= 16)
                {
                    int codec = r.ReadUInt16(), channels = r.ReadUInt16();
                    uint rate = r.ReadUInt32();
                    r.ReadUInt32();
                    frame = r.ReadUInt16();
                    int bits = r.ReadUInt16();
                    if (codec == 65534 && bytes >= 40)
                    {
                        stream.Position += 8;
                        codec = r.ReadUInt16();
                    }
                    if (rate == 0 || channels is not (1 or 2) || frame * 8 != bits * channels ||
                        !(codec == 1 && bits is 8 or 16 or 24 or 32 || codec == 3 && bits is 32 or 64)) return false;
                }
                if (chunk == "data") return frame > 0 && bytes >= frame && bytes % frame == 0;
                stream.Position = next + (bytes & 1);
            }
            return false;
        }

        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        static bool ArrayOfValues(JsonElement e, string key) =>
            e.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 0;
        if (root.ValueKind != JsonValueKind.Object) return false;
        if (extension == ".nam")
        {
            if (!root.TryGetProperty("architecture", out var arch) || arch.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("config", out var cfg) || cfg.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var ver) || ver.ValueKind != JsonValueKind.String) return false;
            return arch.GetString() switch
            {
                "SlimmableContainer" or "Sequential" => cfg.EnumerateObject().Any(),
                "WaveNet" => ArrayOfValues(cfg, "layers") && ArrayOfValues(root, "weights"),
                "LSTM" => cfg.TryGetProperty("hidden_size", out var h) && h.GetInt32() > 0 &&
                          cfg.TryGetProperty("num_layers", out var n) && n.GetInt32() > 0 && ArrayOfValues(root, "weights"),
                _ => !string.IsNullOrWhiteSpace(arch.GetString()) && ArrayOfValues(root, "weights")
            };
        }
        if (extension is not (".json" or ".aidax") || !ArrayOfValues(root, "layers")) return false;
        var layers = root.GetProperty("layers");
        return layers.GetArrayLength() >= 2 && layers.EnumerateArray().All(l =>
            l.ValueKind == JsonValueKind.Object && l.TryGetProperty("type", out var type) &&
            type.ValueKind == JsonValueKind.String && ArrayOfValues(l, "shape")) &&
            ArrayOfValues(layers[0], "weights");
    }

    // The engine indexes stems across all supported extensions. Reuse identical content only.
    public static string ImportPedalFile(EngineService engine, string source)
    {
        string ext = Path.GetExtension(source).ToLowerInvariant();
        bool wav = ext == ".wav";
        string name = Path.GetFileNameWithoutExtension(source);
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Missing filename.");
        using var input = File.OpenRead(source);
        if (!ValidPedal(input, ext)) throw new InvalidDataException("Unsupported pedal file.");
        if (!wav && !IsPedalModel(name)) name = PedalPrefix + name;
        string folder = wav ? "Reverb" : "NAM";
        string[] dirs = { Path.Combine(engine.Client.PluginPath, folder),
                          Path.Combine(AudioService.SettingsFolder, wav ? "ReverbIRs" : "Pedals") };
        foreach (var dir in dirs) Directory.CreateDirectory(dir);
        var existing = dirs.SelectMany(d => Directory.EnumerateFiles(d))
            .ToLookup(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase);
        bool Same(string path)
        {
            if (Path.GetExtension(path) != ext) return false;
            using var other = File.OpenRead(path);
            if (other.Length != input.Length) return false;
            input.Position = 0;
            byte[] a = new byte[65536], b = new byte[65536];
            while (input.Position < input.Length)
            {
                int count = input.Read(a);
                if (count == 0) return false;
                other.ReadExactly(b, 0, count);
                if (!a.AsSpan(0, count).SequenceEqual(b.AsSpan(0, count))) return false;
            }
            return true;
        }

        string stem = name;
        for (int i = 2; existing[stem].Any(p => !Same(p)); i++) stem = name + " (" + i + ")";
        string file = stem + ext;
        foreach (string dir in dirs)
        {
            string dest = Path.Combine(dir, file);
            if (File.Exists(dest))
            {
                if (!Same(dest)) throw new IOException("A pedal file changed.");
                continue;
            }
            input.Position = 0;
            string staging = Path.Combine(dir, Path.GetRandomFileName() + ".tmp");
            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write))
            {
                try { input.CopyTo(output); }
                catch { output.Dispose(); File.Delete(staging); throw; }
            }
            try { File.Move(staging, dest); }
            finally { if (File.Exists(staging)) File.Delete(staging); }
        }
        engine.RescanFiles(folder);
        return Path.Combine(dirs[0], file);
    }

    public enum AssetKind { None, Capture, Ir, Archive }

    public static readonly string[] CaptureExtensions = { ".nam", ".json", ".aidax" };
    public static readonly string[] IrExtensions = { ".wav" };
    public static readonly string[] ArchiveExtensions = { ".zip" };

    /// <summary>The extension decides what a dropped file is, not the page it was dropped on.</summary>
    public static AssetKind KindOf(string path)
    {
        string extension = Path.GetExtension(path);

        if (CaptureExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return AssetKind.Capture;
        if (IrExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return AssetKind.Ir;
        if (ArchiveExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return AssetKind.Archive;

        return AssetKind.None;
    }

    public static string Import(EngineService engine, string source, AssetKind kind) => kind switch
    {
        AssetKind.Capture => CaptureLibrary.Import(engine, source),
        AssetKind.Ir => ImportIr(engine, source),
        _ => source,
    };

    /// <summary>Copies an IR into the engine's Cabinets folder and returns the engine-visible path.</summary>
    public static string ImportIr(EngineService engine, string source)
    {
        if (!File.Exists(source)) return source;

        string name = Path.GetFileName(source);
        string userFolder = Path.Combine(AudioService.SettingsFolder, "IRs");
        string engineFolder = Path.Combine(engine.Client.PluginPath, "Cabinets");

        try
        {
            Directory.CreateDirectory(userFolder);
            CopyOnce(source, Path.Combine(userFolder, name));

            Directory.CreateDirectory(engineFolder);
            string engineCopy = Path.Combine(engineFolder, name);
            CopyOnce(source, engineCopy);

            engine.RescanFiles("Cabinets");
            return engineCopy;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("IR import: " + e.Message);
            return source;
        }
    }

    /// <summary>
    /// Copies a reverb impulse response into the engine's Reverb folder (the ConvoReverb file type, .wav) and
    /// returns the engine-visible path. Same pattern as <see cref="ImportIr"/>: the engine lists files by name
    /// from its data path, so the file only becomes selectable after it is copied there and the folder rescanned.
    /// </summary>
    public static string ImportReverbIr(EngineService engine, string source)
    {
        if (KindOf(source) != AssetKind.Ir) return "";
        try { return ImportPedalFile(engine, source); }
        catch (Exception ex) { Console.Error.WriteLine("Reverb IR import: " + ex.Message); return ""; }
    }

    /// <summary>
    /// Extracts captures / IRs from a .zip into the engine folders and returns the first of each kind
    /// plus the number of files imported. Archive folder paths are ignored: only the file name is used.
    /// </summary>
    public static (string? Capture, string? Ir, int Count) ImportArchive(EngineService engine, string source)
    {
        string? capture = null, ir = null;
        int count = 0;

        try
        {
            using ZipArchive archive = ZipFile.OpenRead(source);

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string name = Path.GetFileName(entry.FullName);
                if (name.Length == 0) continue;

                AssetKind kind = KindOf(name);
                if (kind is not (AssetKind.Capture or AssetKind.Ir)) continue;

                bool isCapture = kind == AssetKind.Capture;
                string stem = Path.GetFileNameWithoutExtension(name);
                string engineFolder = Path.Combine(engine.Client.PluginPath, isCapture ? "NAM" : "Cabinets");
                string userFolder = Path.Combine(AudioService.SettingsFolder, isCapture ? "Captures" : "IRs");
                Directory.CreateDirectory(engineFolder);
                Directory.CreateDirectory(userFolder);

                string engineCopy = Path.Combine(engineFolder, name);
                if (!CanCopyTo(engineCopy, stem))
                {
                    // Already imported: select the existing entry instead of failing or duplicating it.
                    if (isCapture) capture ??= engineCopy;
                    else ir ??= engineCopy;
                    continue;
                }

                using (Stream input = entry.Open())
                using (Stream output = File.Create(engineCopy))
                    input.CopyTo(output);
                count++;

                using (Stream input = entry.Open())
                    CopyStreamOnce(input, Path.Combine(userFolder, name));

                if (isCapture) capture ??= engineCopy;
                else ir ??= engineCopy;
            }

            if (capture != null) engine.RescanFiles("NAM");
            if (ir != null) engine.RescanFiles("Cabinets");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Archive import: " + e.Message);
        }

        return (capture, ir, count);
    }

    static void CopyOnce(string source, string destination)
    {
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase)) return;
        if (!CanCopyTo(destination, Path.GetFileNameWithoutExtension(source))) return;

        File.Copy(source, destination);
    }

    static void CopyStreamOnce(Stream source, string destination)
    {
        if (!CanCopyTo(destination, Path.GetFileNameWithoutExtension(destination))) return;

        using Stream output = File.Create(destination);
        source.CopyTo(output);
    }

    static bool CanCopyTo(string destination, string stem)
    {
        if (File.Exists(destination)) return false;

        // The engine lists files by name without the extension, so foo.nam and foo.json would be one entry.
        string? folder = Path.GetDirectoryName(destination);
        return folder != null && !Directory.EnumerateFiles(folder)
            .Any(p => string.Equals(Path.GetFileNameWithoutExtension(p), stem, StringComparison.OrdinalIgnoreCase));
    }
}
