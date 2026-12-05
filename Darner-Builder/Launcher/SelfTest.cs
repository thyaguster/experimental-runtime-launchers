using System.Diagnostics;
using System.Text.Json;

namespace NvidiaLauncher;

internal static class SelfTest
{
    internal static int Run()
    {
        var result = Path.Combine(PortableLayout.Base, "verification.txt");
        if (File.Exists(PortableLayout.Config)) { File.WriteAllText(result, "Refused tests in a configured user installation. Use a clean package copy."); return 1; }
        var data = Path.Combine(PortableLayout.Base, "test-data-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Check(bool ok, string description) { if (!ok) throw new Exception(description); }
            PortableLayout.Initialize(data, "", false);
            PortableLayout.Initialize(data, "", true);
            var engineDir = Path.Combine(data, "Engine", "versions", "fixture");
            Directory.CreateDirectory(engineDir);
            var engine = Path.Combine(engineDir, "darner.exe");
            File.WriteAllText(engine, "Synthetic test fixture, never executed.");
            File.WriteAllText(Path.Combine(engineDir, "nvidia-launcher-format.txt"), "foxhound");
            File.WriteAllText(Path.Combine(engineDir, "nvidia-preset.json"), "{\"VICTORY_TEXTURE_POOL\":\"524288\"}");
            File.WriteAllText(Path.Combine(data, "Engine", "current.json"), JsonSerializer.Serialize(new { commit = new string('a', 40), executable = "versions/fixture/darner.exe", diagnostics = false }));
            var settings = new Settings { GameExe = @"D:\game folder\game.exe", EngineExe = engine };
            foreach (var command in new[] { "run", "preload", "warm", "inspect" })
            {
                var start = Program.EngineCommand(settings, command);
                Check(start.RedirectStandardInput, "Hidden console input must not block startup.");
                Check(start.Environment["DARNER_HOME"] == Program.StateDir && start.Environment["DARNER_CACHE_DIR"] == Path.Combine(Program.StateDir, "cache", "darner"), "Portable cache path is isolated.");
                if (command == "preload") Check(start.ArgumentList.SequenceEqual(new[] { "play", settings.GameExe, "--preload" }), "Preload must use the native window.");
                if (command == "run") Check(start.ArgumentList.SequenceEqual(new[] { "play", settings.GameExe }), "Native game startup.");
            }
            var release = "[{\"draft\":false,\"tag_name\":\"darner-v0.2.0\",\"assets\":[{\"name\":\"darner-builder-0.2.0-win-x64.exe\",\"size\":500,\"digest\":\"sha256:" + new string('a', 64) + "\",\"browser_download_url\":\"https://github.com/thyaguster/experimental-runtime-launchers/releases/download/darner-v0.2.0/darner-builder-0.2.0-win-x64.exe\"}]}]";
            Check(LauncherUpdates.Parse(release, new Version(0, 1, 0))?.Version == new Version(0, 2, 0), "GitHub launcher release discovery.");
            Check(LauncherUpdates.Parse(release, new Version(0, 2, 0)) is null, "Current launcher must not downgrade.");
            foreach (var bad in new[] { release.Replace("https://github.com/", "https://untrusted.invalid/"), release.Replace("sha256:", "bad:") })
            {
                var rejected = false; try { LauncherUpdates.Parse(bad, new Version(0, 1, 0)); } catch (IOException) { rejected = true; }
                Check(rejected, "Untrusted locations and missing checksums must be refused.");
            }
            var buffer = new ProcessOutput();
            for (var i = 0; i < 10000; i++) buffer.Add("Progress " + i);
            Check(buffer.Drain(2001).Count <= 2001, "Output buffer must stay bounded.");
            using var form = new LauncherForm(false);
            form.Show(); Application.DoEvents();
            form.ShowFolderSettings();
            Check(form.FolderControlsEditable, "Folder controls must be editable inside the main launcher.");
            form.PreviewUpdateState("building");
            Check(!form.FolderControlsEditable, "Folder changes must be blocked during active tasks.");
            form.PreviewUpdateState("current");
            Check(form.FolderControlsEditable, "Folder controls must return after active tasks.");
            var cancellation = form.VerifyPreloadCancellation();
            var watch = Stopwatch.StartNew();
            while (!cancellation.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(15)) { Application.DoEvents(); Thread.Sleep(10); }
            Check(cancellation.IsCompleted, "Cancellation test timed out.");
            cancellation.GetAwaiter().GetResult();
            form.Close();
            File.WriteAllText(result, "PASS: clean portable setup/reattach, isolated storage, native preload arguments, GitHub release validation, downgrade rejection, responsive logging and compiler-tree cancellation. No real engine or game executed.");
            return 0;
        }
        catch (Exception error) { File.WriteAllText(result, error.ToString()); return 1; }
        finally
        {
            foreach (var name in new[] { "Source", "Engine", "launcher-data" })
            {
                var dir = new DirectoryInfo(Path.Combine(Program.Root, name));
                if (dir.LinkTarget is not null && string.Equals(Path.GetDirectoryName(dir.ResolveLinkTarget(true)?.FullName ?? ""), data, StringComparison.OrdinalIgnoreCase)) dir.Delete();
            }
            File.Delete(PortableLayout.Config);
            // Fixture contents stay in the clean test copy for package verification.
        }
    }
}
