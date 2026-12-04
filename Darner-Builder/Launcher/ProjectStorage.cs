using System.Diagnostics;

internal static class ProjectStorage
{
    internal static string FindRoot(string stateDirectory)
    {
        var directory = new DirectoryInfo(stateDirectory);
        var actual = directory.Exists ? directory.ResolveLinkTarget(true)?.FullName ?? directory.FullName : directory.FullName;
        return Directory.GetParent(actual)!.FullName;
    }

    internal static ProcessStartInfo ChangeCommand(string launcherRoot, string destination)
    {
        if (string.IsNullOrWhiteSpace(destination) || !Path.IsPathFullyQualified(destination))
            throw new ArgumentException("Choose an absolute project folder path.");
        var localScript = Path.Combine(launcherRoot, "Set-ProjectFolder.ps1");
        var script = File.Exists(localScript) ? localScript : Path.GetFullPath(Path.Combine(launcherRoot, "..", "tools", "Set-ProjectFolder.ps1"));
        if (!File.Exists(script)) throw new FileNotFoundException("Set-ProjectFolder.ps1 is missing from the shared tools folder.");
        var start = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = launcherRoot, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-ProjectRoot", launcherRoot, "-Destination", Path.GetFullPath(destination) })
            start.ArgumentList.Add(arg);
        return start;
    }
}

internal static class ProjectRecovery
{
    internal static bool Ensure(string root)
    {
        try
        {
            var paths = new[] { "launcher-data", "Engine", "Source", "LauncherApp", "LauncherApp-v2", "LauncherApp-v3", "LauncherApp-v4", "Launcher/bin", "Launcher/obj", "Source/target", "Source/out", "build", "work" };
            var missing = paths.Any(relative =>
            {
                var link = new DirectoryInfo(Path.Combine(root, relative));
                var target = link.LinkTarget;
                return target is not null && !Directory.Exists(Path.GetFullPath(Path.Combine(link.Parent!.FullName, target)));
            });
            missing |= Directory.Exists(Path.Combine(root, "launcher-data")) && !File.Exists(Path.Combine(root, "launcher-data", "settings.json"));
            if (!missing) return true;
            var script = Path.GetFullPath(Path.Combine(root, "..", "tools", "Repair-ProjectStorage.ps1"));
            var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-ProjectRoot", root }) start.ArgumentList.Add(arg);
            using var child = Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync(); var error = child.StandardError.ReadToEndAsync();
            child.WaitForExit(); Task.WaitAll(output, error);
            if (child.ExitCode != 0) throw new IOException(error.Result);
            return true;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Project storage recovery", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    internal static string Notice(string root)
    {
        var path = Path.Combine(root, "launcher-data", "recovery-note.txt");
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }
}
