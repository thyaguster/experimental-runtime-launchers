using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NvidiaLauncher;

internal sealed record LauncherRelease(Version Version, Uri Download, string Sha256, long Size);

internal static class LauncherUpdates
{
    internal const string Repository = "thyaguster/experimental-runtime-launchers";
    static readonly HttpClient http = CreateClient();
    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DarnerBuilder/" + PortableLayout.Version);
        return client;
    }
    internal static LauncherRelease? Parse(string json, Version current)
    {
        if (json.Length > 4_000_000) throw new IOException("Release response is too large.");
        using var document = JsonDocument.Parse(json);
        LauncherRelease? newest = null;
        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!Regex.IsMatch(tag, @"^darner-v\d+\.\d+\.\d+$") || !Version.TryParse(tag[8..], out var version) || version <= current) continue;
            var name = $"darner-builder-{version}-win-x64.exe";
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != name) continue;
                var url = asset.GetProperty("browser_download_url").GetString();
                if (url != $"https://github.com/{Repository}/releases/download/{tag}/{name}") throw new IOException("Unexpected launcher download location.");
                var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() ?? "" : "";
                if (!Regex.IsMatch(digest, "^sha256:[a-fA-F0-9]{64}$")) throw new IOException("GitHub has not supplied a usable SHA-256 digest for this release.");
                var size = asset.GetProperty("size").GetInt64();
                if (size <= 0 || size > 256L * 1024 * 1024) throw new IOException("Unexpected launcher asset size.");
                if (newest is null || version > newest.Version) newest = new(version, new Uri(url!), digest[7..], size);
            }
        }
        return newest;
    }
    internal static async Task<LauncherRelease?> Check()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases?per_page=50", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > 4_000_000) throw new IOException("Release response is too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var bytes = new MemoryStream();
        var buffer = new byte[16384]; int read;
        while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0) { if (bytes.Length + read > 4_000_000) throw new IOException("Release response is too large."); bytes.Write(buffer, 0, read); }
        return Parse(System.Text.Encoding.UTF8.GetString(bytes.ToArray()), Version.Parse(PortableLayout.Version));
    }
    internal static async Task<string> Download(LauncherRelease release)
    {
        var folder = Path.Combine(PortableLayout.Base, ".launcher-updates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Darner Builder.exe");
        try
        {
            using var response = await http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync();
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[65536]; long count = 0; int read;
                while ((read = await input.ReadAsync(buffer)) > 0)
                {
                    count += read;
                    if (count > release.Size) throw new IOException("Downloaded asset exceeds its declared size.");
                    await output.WriteAsync(buffer.AsMemory(0, read));
                }
                if (count != release.Size) throw new IOException("Launcher download is incomplete.");
            }
            if (!Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("Launcher SHA-256 verification failed. Nothing was installed.");
            var version = FileVersionInfo.GetVersionInfo(path);
            if (version.FileMajorPart != release.Version.Major || version.FileMinorPart != release.Version.Minor || version.FileBuildPart != release.Version.Build) throw new IOException("Downloaded launcher version does not match the release.");
            return path;
        }
        catch { File.Delete(path); throw; }
    }
    internal static void Schedule(string staged, string digest)
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Program.Root, "Apply-LauncherUpdate.ps1"), "-Staged", staged, "-Target", Environment.ProcessPath!, "-ExpectedSha256", digest, "-LauncherId", Environment.ProcessId.ToString(), "-StartTicks", Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks.ToString() }) start.ArgumentList.Add(arg);
        Process.Start(start);
    }
}
