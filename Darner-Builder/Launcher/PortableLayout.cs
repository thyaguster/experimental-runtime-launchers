using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace NvidiaLauncher;

internal static class PortableLayout
{
    internal static readonly string Version = typeof(PortableLayout).Assembly.GetName().Version!.ToString(3);
    internal static string Base => AppContext.BaseDirectory;
    internal static string Config => Path.Combine(Base, "darner-project.json");
    static readonly Lazy<string> root = new(ExtractSupport);
    internal static string Root => root.Value;

    static string ExtractSupport()
    {
        var target = Path.Combine(Base, "Support", Version);
        var assembly = typeof(PortableLayout).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Support/", StringComparison.Ordinal)))
        {
            var relative = name[8..].Replace('\\', '/');
            var path = Path.GetFullPath(Path.Combine(target, relative));
            if (!path.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid support resource path.");
            for (var dir = new DirectoryInfo(Path.GetDirectoryName(path)!); dir is not null; dir = dir.Parent)
                if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Launcher support folders must not be links.");
            using var input = assembly.GetManifestResourceStream(name)!;
            using var bytes = new MemoryStream(); input.CopyTo(bytes);
            var content = bytes.ToArray();
            if (File.Exists(path))
            {
                if (!SHA256.HashData(File.ReadAllBytes(path)).SequenceEqual(SHA256.HashData(content))) throw new IOException("Support file changed: " + relative + ". Keep it for review and extract a fresh release to another folder.");
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(content);
        }
        return Path.Combine(target, "Darner");
    }

    internal static bool EnsureProject()
    {
        using var migrationGuard = new FileStream(Config + ".move-lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(Config))
        {
            var configured = JsonSerializer.Deserialize<ProjectLocation>(File.ReadAllText(Config)) ?? throw new IOException("Invalid project location.");
            Initialize(Path.GetFullPath(Path.Combine(Base, configured.DataRoot)), "", true);
            return true;
        }
        return FirstRun.Ensure(Root, "Darner Builder");
    }

    internal static void Initialize(string data, string game, bool attach)
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Root, "Initialize-Project.ps1"), "-ProjectRoot", Root, "-DataRoot", data }) start.ArgumentList.Add(arg);
        if (attach) start.ArgumentList.Add("-Attach");
        if (game.Length > 0) { start.ArgumentList.Add("-GameExe"); start.ArgumentList.Add(game); }
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit(); Task.WaitAll(stdout, stderr);
        if (process.ExitCode != 0) throw new IOException(stderr.Result);
        if (!attach)
        {
            var relative = Path.GetRelativePath(Base, data);
            var location = relative.StartsWith("..") || Path.IsPathFullyQualified(relative) ? Path.GetFullPath(data) : relative;
            File.WriteAllText(Config + ".tmp", JsonSerializer.Serialize(new ProjectLocation(location)));
            File.Move(Config + ".tmp", Config, true);
        }
    }
    internal sealed record ProjectLocation(string DataRoot);
}
