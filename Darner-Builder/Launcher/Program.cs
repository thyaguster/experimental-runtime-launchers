using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace NvidiaLauncher;

internal static class Program
{
    internal static bool IsDarner(string engine) => Path.GetFileName(engine).Equals("darner.exe", StringComparison.OrdinalIgnoreCase);
    internal static void ApplyRuntimeEnvironment(ProcessStartInfo start, string engine)
    {
        if (!IsDarner(engine)) return;
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment["DARNER_" + key[8..]] = start.Environment[key];
            start.Environment.Remove(key);
        }
        // Darner's renamed translator gets its own cache; legacy caches remain
        // available for rollback, and both engines use the existing saves.
        start.Environment["DARNER_CACHE_DIR"] = Path.Combine(RuntimeDir, "cache", "darner");
        start.Environment["DARNER_HOME"] = RuntimeDir;
        start.Environment["DARNER_DATA_DIR"] = Path.Combine(RuntimeDir, "saves");
        start.WorkingDirectory = RuntimeDir;
    }
    internal static readonly string Root = PortableLayout.Root;
    internal static readonly string StateDir = Path.Combine(Root, "launcher-data");
    internal static readonly string RuntimeDir = StateDir;

    [STAThread]
    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception error) { MessageBox.Show(error.Message, "Darner Builder", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
    }
    static int Run(string[] args)
    {
        ApplicationConfiguration.Initialize();

        if (args.Contains("--self-test")) return SelfTest.Run();
        if (args.Length == 2 && args[0] == "--mock-flood")
        {
            using var worker = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--mock-worker", args[1] } })!;
            while (true) Console.WriteLine("Synthetic preload progress " + new string('x', 160));
        }
        if (args.Length == 2 && args[0] == "--mock-worker")
        {
            File.WriteAllText(args[1], Environment.ProcessId.ToString());
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }
        if (args.Contains("--mock-input"))
        {
            var redirected = Console.IsInputRedirected;
            var eof = Console.In.ReadLine() is null;
            File.WriteAllText(args[1], JsonSerializer.Serialize(new { redirected, eof }));
            return 0;
        }
        if (args.Contains("--mock-engine"))
        {
            File.WriteAllText(args[1], JsonSerializer.Serialize(new { args, game = Environment.GetEnvironmentVariable("VICTORY_GAME_DIR"), preset = Environment.GetEnvironmentVariable("VICTORY_TEXTURE_NO_WAIT") }));
            Console.WriteLine("mock stdout");
            Console.Error.WriteLine("mock stderr");
            return 7;
        }
        if (args.Length == 2 && args[0] == "--preview-first-run")
        {
            FirstRun.Ensure(Program.Root, "Darner", args[1]);
            return 0;
        }

        if (!args.Contains("--preview") && !PortableLayout.EnsureProject()) return 0;
        using var form = new LauncherForm(!args.Contains("--preview"));
        if (args.Length >= 2 && args[0] == "--preview")
        {
            if (args.Length >= 4) form.Size = new Size(int.Parse(args[2]), int.Parse(args[3]));
            form.Show();
            Application.DoEvents();
            if (args.Length == 5 && args[4] != "scroll" && args[4] != "folders") { form.PreviewUpdateState(args[4]); Application.DoEvents(); }
            if (args.Length == 5 && args[4] == "folders") { form.PreviewFolderSettings(); Application.DoEvents(); }
            if (args.Length == 5 && args[4] == "scroll")
            {
                var split = form.Controls.OfType<SplitContainer>().Single();
                var viewport = split.Panel1.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<Panel>().Single(panel => panel.AutoScroll);
                viewport.AutoScrollPosition = new Point(0, viewport.VerticalScroll.Maximum);
                Application.DoEvents();
            }
            using var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
            bitmap.Save(args[1]);
            return 0;
        }
        using var session = new FileStream(Path.Combine(StateDir, "launcher-session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Application.Run(form);
        return 0;
    }

    internal static ProcessStartInfo EngineCommand(Settings settings, string command)
    {
        if (command is not ("run" or "inspect" or "preload" or "shaders" or "warm" or "config" or "get-dlss")) throw new ArgumentException("Unsupported VIctory-NVIDIA action.");
        var exe = Path.GetFullPath(settings.GameExe);
        var start = new ProcessStartInfo(Path.GetFullPath(settings.EngineExe))
        {
            WorkingDirectory = StateDir, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true
        };
        start.Environment["VICTORY_GAME_DIR"] = Path.GetDirectoryName(exe)!;
        // Do not inherit unrelated diagnostics or scripted key presses from the shell.
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("DARNER_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("LEONIDA_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("XCL_", StringComparison.OrdinalIgnoreCase)).ToArray())
            if (key != "VICTORY_GAME_DIR") start.Environment.Remove(key);
        start.Environment["VICTORY_CACHE_DIR"] = Path.Combine(StateDir, "cache");
        start.Environment["VICTORY_DATA_DIR"] = Path.Combine(StateDir, "saves");
        start.Environment["VICTORY_HOME"] = StateDir;
        if (command == "preload")
        {
            if (!IsDarner(settings.EngineExe)) throw new InvalidOperationException("Preload shaders requires a Darner engine. Select the installed Darner build.");
            // F1 enters play --preload: it owns the progress window, Play now,
            // Quit, completion markers and transition into the game. The
            // standalone preload command only supplies the console worker.
            if (!settings.UpstreamDefaults) NvidiaPreset.Apply(start, settings);
            start.ArgumentList.Add("play");
            start.ArgumentList.Add(exe);
            start.ArgumentList.Add("--preload");
            ApplyRuntimeEnvironment(start, settings.EngineExe);
            return start;
        }
        // Use the executable's own startup, exactly as a double click does.
        // It owns defaults, NVIDIA SDK discovery and persisted F1 settings.
        if (command == "get-dlss" || command == "run" && settings.UpstreamDefaults && NvidiaPreset.IsModern(settings.EngineExe))
        {
            start.ArgumentList.Add(command == "get-dlss" ? "get-dlss" : "play");
            if (command == "run") start.ArgumentList.Add(exe);
            ApplyRuntimeEnvironment(start, settings.EngineExe);
            return start;
        }
        start.Environment.Remove("RUST_LOG");
        start.Environment["VICTORY_LOG"] = "warn";
        if (command is "run" or "warm" or "shaders") NvidiaPreset.Apply(start, settings);
        start.ArgumentList.Add(command);
        if (command == "shaders")
        {
            foreach (var path in WarmInputs(exe)) start.ArgumentList.Add(path);
            start.ArgumentList.Add("--jobs"); start.ArgumentList.Add("4");
        }
        else if (command == "warm") { start.ArgumentList.Add("--used"); start.ArgumentList.Add("--jobs"); start.ArgumentList.Add("4"); }
        else if (command != "config") start.ArgumentList.Add(exe);
        if (command == "run")
        {
            start.ArgumentList.Add("--execute");
            start.ArgumentList.Add("--console");
            start.ArgumentList.Add(settings.SeriesS ? "series-s" : "series-x");
            start.ArgumentList.Add("--unimplemented"); start.ArgumentList.Add("trap");
        }
        ApplyRuntimeEnvironment(start, settings.EngineExe);
        return start;
    }

    internal static string[] WarmInputs(string gameExe)
    {
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Darner-Mirror", "Darner", "Foxhound", "Belobug-AMD", "VIctory-NVIDIA", "CoolFox", "DexNom", "VIctory", "XCL", "Leonida", "Xbox2Windows", "LauncherRelease" };
        var ownData = Path.GetFullPath(ProjectStorage.FindRoot(StateDir));
        var inputs = Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(Path.GetFullPath(gameExe))!)
            .Where(path => !excluded.Contains(Path.GetFileName(path)) && !Path.GetFullPath(path).Equals(ownData, StringComparison.OrdinalIgnoreCase))
            .Where(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0).ToArray();
        if (inputs.Length == 0 || inputs.Sum(path => path.Length + 3) > 24000) throw new InvalidOperationException("The package file list is empty or too large for shader warm-up.");
        return inputs;
    }
}

internal sealed class Settings
{
    public string GameExe { get; set; } = "";
    public string EngineExe { get; set; } = EngineInstall.CurrentExecutable;
    public bool SeriesS { get; set; } = true;
    public bool RayTracing { get; set; }
    public bool ParetoResidency { get; set; } = true;
    public bool RecordPipelines { get; set; } = true;
    public int RenderHeight { get; set; } = 540;
    public bool Quality { get; set; }
    public bool SmoothMotion { get; set; }
    public bool UpstreamDefaults { get; set; } = true;
    public string Adapter { get; set; } = "";
    internal static string FilePath => Path.Combine(Program.StateDir, "settings.json");
    internal static Settings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
            settings.EngineExe = EngineInstall.CurrentExecutable;
            return settings;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
    internal void Save()
    {
        Directory.CreateDirectory(Program.StateDir);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(FilePath + ".tmp", FilePath, true);
    }
}

internal static class EngineInstall
{
    internal static readonly string LegacyExecutable = Path.Combine(Program.Root, "Source", "target", "release", "victory.exe");
    internal static string CurrentExecutable
    {
        get
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Program.Root, "Engine", "current.json")));
                var root = Path.Combine(Program.Root, "Engine") + Path.DirectorySeparatorChar;
                var path = Path.GetFullPath(Path.Combine(root, json.RootElement.GetProperty("executable").GetString()!));
                return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? path : LegacyExecutable;
            }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or ArgumentException or UnauthorizedAccessException) { return LegacyExecutable; }
        }
    }
    internal static bool IsManaged(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return full.Equals(LegacyExecutable, StringComparison.OrdinalIgnoreCase) || full.StartsWith(Path.Combine(Program.Root, "Engine") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }
    internal static string VersionLabel
    {
        get
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Program.Root, "Engine", "current.json")));
                var commit = json.RootElement.GetProperty("commit").GetString()!;
                return "Installed engine: " + commit[..Math.Min(commit.Length, 12)];
            }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or UnauthorizedAccessException) { return "Installed engine: not built yet"; }
        }
    }
}

internal sealed class LauncherForm : Form
{
    readonly CheckBox upstreamDefaults = new DarkCheckBox() { Text = "Use upstream startup defaults (recommended; change settings with F1 in game)", AutoSize = true };
    readonly CheckBox rayTracing = new DarkCheckBox() { Text = "Keep ray passes (experimental)", AutoSize = true };
    readonly CheckBox quality = new DarkCheckBox() { Text = "Quality mode (slower)", AutoSize = true };
    readonly CheckBox smoothMotion = new DarkCheckBox() { Text = "Use victory_sm.exe (NVIDIA App profile)", AutoSize = true };
    readonly ComboBox resolution = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    readonly Label resolutionDefault = new() { Text = "Engine default", AutoSize = true, ForeColor = Color.FromArgb(164, 176, 194), Margin = new Padding(3, 6, 3, 0) };
    readonly TextBox adapter = new() { Width = 170, PlaceholderText = "Default GPU / e.g. #1" };
    readonly TextBox game = new(), engine = new(), projectFolder = new();
    readonly CheckBox pareto = new DarkCheckBox() { Text = "NVIDIA preset (upstream defaults)", AutoSize = true };
    readonly CheckBox recordPipelines = new DarkCheckBox() { Text = "Record used pipelines for warm-up", AutoSize = true };
    readonly CheckBox console = new DarkCheckBox() { Text = "Xbox Series S mode", AutoSize = true };
    readonly RichTextBox log = new() { ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(18, 22, 30), ForeColor = Color.FromArgb(198, 212, 228), Font = new Font("Consolas", 9), Dock = DockStyle.Fill, WordWrap = false };
    readonly Label status = new() { AutoSize = true, ForeColor = Color.FromArgb(117, 222, 185), Margin = new Padding(0, 8, 0, 8) };
    readonly Label version = new() { AutoSize = true, ForeColor = Color.FromArgb(153, 166, 185), Margin = new Padding(0, 8, 0, 8) };
    readonly List<Control> actions = new();
    readonly Button stop;
    readonly Button updateButton;
    readonly Button launcherUpdateButton;
    readonly Label launcherUpdateStatus = new() { AutoSize = true, ForeColor = Color.FromArgb(153, 166, 185), Margin = new Padding(0, 6, 0, 0) };
    LauncherRelease? launcherRelease;
    readonly Label updateBanner = new() { AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold), Margin = new Padding(0, 8, 0, 4) };
    readonly ProgressBar taskProgress = new() { Height = 9, Dock = DockStyle.Top, MarqueeAnimationSpeed = 35, Margin = new Padding(0, 4, 0, 2), Visible = false };
    readonly UpdateFeedback updateFeedback = new();
    readonly System.Windows.Forms.Timer activityTimer = new() { Interval = 1000 };
    readonly System.Windows.Forms.Timer outputTimer = new() { Interval = 100 };
    readonly ProcessOutput pendingOutput = new();
    readonly object logLock = new();
    readonly Stopwatch taskClock = new();
    string? updateOperation;
    string taskStage = "";
    bool cancelled;
    bool preloading;
    Process? process;
    StreamWriter? logFile;
    bool busy;

    public LauncherForm(bool checkOnOpen = true)
    {
        Text = "Darner Builder (unofficial)";
        Size = new Size(1200, 1020);
        MinimumSize = new Size(1000, 780);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(26, 31, 42);
        ForeColor = Color.FromArgb(232, 237, 245);
        Font = new Font("Segoe UI", 10);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = new Size(1180, 960), SplitterWidth = 8, Panel1MinSize = 250, Panel2MinSize = 180, SplitterDistance = 620, BackColor = Color.FromArgb(52, 62, 78) };
        Controls.Add(split);
        split.Panel1.BackColor = BackColor; split.Panel2.BackColor = BackColor;
        // Reserve a separate bottom row for actions. Only the settings scroll;
        // shrinking the window or dragging the divider cannot cover buttons.
        var upper = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, BackColor = BackColor };
        upper.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        upper.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        upper.RowStyles.Add(new RowStyle(SizeType.Absolute, 300));
        split.Panel1.Controls.Add(upper);
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = BackColor, Margin = Padding.Empty };
        DarkScrollbars.Apply(viewport);
        DarkScrollbars.Apply(log);
        upper.Controls.Add(viewport, 0, 0);
        var commands = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(22, 8, 22, 4), Margin = Padding.Empty, BackColor = BackColor };
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < 7; row++) commands.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        upper.Controls.Add(commands, 0, 1);
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(22), ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        viewport.Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "Darner Builder", Font = new Font("Segoe UI", 30, FontStyle.Bold), AutoSize = true, Margin = new Padding(0) });
        var sourceLink = new LinkLabel { Text = "TrustNo1 / Darner · git.gtahub.st/TrustNo1/Darner", AutoSize = true, LinkColor = Color.FromArgb(117, 222, 185), Margin = new Padding(0, 3, 0, 12) };
        sourceLink.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo("https://git.gtahub.st/TrustNo1/Darner") { UseShellExecute = true });
        layout.Controls.Add(sourceLink);
        var hint = new Label { Text = "Unofficial experimental builder. Downloads Darner source and builds it locally.\nNo game files or engine binaries are included. Run one task or game at a time.", AutoSize = true, ForeColor = Color.FromArgb(244, 199, 126), Margin = new Padding(0, 0, 0, 16) };
        layout.Controls.Add(hint);
        layout.Controls.Add(PathRow("GAME EXECUTABLE", game, "Select the game executable"));
        layout.Controls.Add(PathRow("PROJECT DATA FOLDER — source, builds, shaders, caches and saves", projectFolder, "Choose an empty project folder", true));
        layout.Controls.Add(PathRow("ENGINE — separate TrustNo1 build", engine, "Select darner.exe or the legacy victory.exe"));
        layout.Controls.Add(upstreamDefaults); actions.Add(upstreamDefaults);
        var options = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 8) };
        options.Controls.Add(pareto); options.Controls.Add(recordPipelines);
        options.Controls.Add(console);
        options.Controls.Add(rayTracing); actions.Add(rayTracing);
        options.Controls.Add(quality); options.Controls.Add(smoothMotion);
        options.Controls.Add(new Label { Text = "Legacy render height", AutoSize = true, Margin = new Padding(5, 6, 2, 0) });
        resolution.Items.AddRange(new object[] { "480", "540", "720", "1080", "1440", "2160" }); options.Controls.Add(resolution);
        options.Controls.Add(resolutionDefault);
        resolution.BackColor = Color.FromArgb(39, 46, 60); resolution.ForeColor = ForeColor; resolution.FlatStyle = FlatStyle.Flat;
        resolution.DrawMode = DrawMode.OwnerDrawFixed;
        resolution.DrawItem += (_, e) =>
        {
            using var brush = new SolidBrush(resolution.BackColor); e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Index >= 0) TextRenderer.DrawText(e.Graphics, resolution.Items[e.Index]!.ToString(), resolution.Font, e.Bounds, resolution.Enabled ? ForeColor : Color.FromArgb(164, 176, 194), TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        };
        options.Controls.Add(new Label { Text = "GPU (optional)", AutoSize = true, Margin = new Padding(5, 6, 2, 0) });
        options.Controls.Add(adapter);
        adapter.BackColor = Color.FromArgb(39, 46, 60); adapter.ForeColor = ForeColor;
        actions.Add(quality); actions.Add(smoothMotion); actions.Add(resolution); actions.Add(adapter);
        actions.Add(pareto); actions.Add(recordPipelines); actions.Add(console);
        layout.Controls.Add(options);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        buttons.Controls.Add(ActionButton("Launch game", async () => await RunEngine("run"), true));
        buttons.Controls.Add(ActionButton("Inspect EXE", async () => await RunEngine("inspect")));
        buttons.Controls.Add(ActionButton("Install / update NVIDIA DLSS", async () => await RunEngine("get-dlss")));
        buttons.Controls.Add(ActionButton("Preload shaders + play", async () => await RunEngine("preload")));
        buttons.Controls.Add(ActionButton("Warm used pipelines", async () => await RunEngine("warm")));
        buttons.Controls.Add(ActionButton("Compute SHA-256", VerifyHash));
        buttons.Controls.Add(ActionButton("Build engine", BuildEngine));
        stop = ActionButton("Stop", Stop);
        actions.Remove(stop);
        stop.Enabled = false;
        buttons.Controls.Add(stop);
        commands.Controls.Add(buttons);
        var links = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        links.Controls.Add(ActionButton("Open logs / saves", () => { Directory.CreateDirectory(Program.StateDir); Process.Start(new ProcessStartInfo(Path.Combine(ProjectStorage.FindRoot(Program.RuntimeDir), "launcher-data")) { UseShellExecute = true }); return Task.CompletedTask; }));
        links.Controls.Add(ActionButton("Project README", () => { Process.Start(new ProcessStartInfo("https://git.gtahub.st/TrustNo1/Darner#readme") { UseShellExecute = true }); return Task.CompletedTask; }));
        links.Controls.Add(ActionButton("Folders / paths", () => { ShowFolderSettings(); return Task.CompletedTask; }));
        links.Controls.Add(ActionButton("Check launcher updates", CheckLauncherUpdate));
        launcherUpdateButton = ActionButton("Update launcher", InstallLauncherUpdate, true);
        launcherUpdateButton.Enabled = false;
        links.Controls.Add(launcherUpdateButton);
        launcherUpdateStatus.Text = "Launcher " + PortableLayout.Version + " · GitHub updates are separate from Darner engine updates";
        links.Controls.Add(launcherUpdateStatus);
        commands.Controls.Add(links);
        commands.Controls.Add(updateBanner);
        var updates = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        updates.Controls.Add(ActionButton("Restore source", () => RunSetupAction("Clone-Upstream.ps1", "Clone upstream")));
        updates.Controls.Add(ActionButton("Prerequisites", () => RunSetupAction("Check-Prerequisites.ps1", "Prerequisite check")));
        updates.Controls.Add(ActionButton("Check updates", () => UpdateEngine("Check")));
        updateButton = ActionButton("Update engine", () => UpdateEngine("Update"), true);
        updates.Controls.Add(updateButton);
        updates.Controls.Add(ActionButton("Roll back", () => UpdateEngine("Rollback")));
        commands.Controls.Add(updates);
        version.Text = EngineInstall.VersionLabel;
        commands.Controls.Add(version);
        commands.Controls.Add(taskProgress);
        commands.Controls.Add(status);
        void SizeCommandArea()
        {
            var width = Math.Max(200, upper.ClientSize.Width - commands.Padding.Horizontal);
            status.MaximumSize = updateBanner.MaximumSize = launcherUpdateStatus.MaximumSize = new Size(width, 0);
            var height = commands.Padding.Vertical;
            foreach (Control row in commands.Controls)
                height += row.GetPreferredSize(new Size(Math.Max(1, width - row.Margin.Horizontal), 0)).Height + row.Margin.Vertical;
            upper.RowStyles[1].Height = height;
            var minimum = Math.Min(height + 90, Math.Max(250, split.Height - split.Panel2MinSize - split.SplitterWidth));
            if (split.Panel1MinSize != minimum) split.Panel1MinSize = minimum;
        }
        upper.ClientSizeChanged += (_, _) => SizeCommandArea();
        status.TextChanged += (_, _) => SizeCommandArea();
        updateBanner.TextChanged += (_, _) => SizeCommandArea();
        launcherUpdateStatus.TextChanged += (_, _) => SizeCommandArea();
        SizeCommandArea();
        viewport.ClientSizeChanged += (_, _) => hint.MaximumSize = new Size(Math.Max(200, viewport.ClientSize.Width - 50), 0);
        // Preserve useful log space initially, and keep all action rows above it.
        Shown += (_, _) => split.SplitterDistance = Math.Clamp((int)(ClientSize.Height * .72), split.Panel1MinSize, Math.Max(split.Panel1MinSize, split.Height - split.Panel2MinSize - split.SplitterWidth));
        var output = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(22, 8, 22, 16) };
        output.RowStyles.Add(new RowStyle(SizeType.AutoSize)); output.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        output.Controls.Add(new Label { Text = "SESSION OUTPUT — drag the divider above to resize", AutoSize = true, ForeColor = Color.FromArgb(153, 166, 185), Margin = new Padding(0, 0, 0, 8) });
        output.Controls.Add(log); split.Panel2.Controls.Add(output);
        var saved = Settings.Load();
        var recoveryNotice = ProjectRecovery.Notice(Program.Root);
        if (!string.IsNullOrEmpty(recoveryNotice)) Write(recoveryNotice);
        game.Text = saved.GameExe; engine.Text = saved.EngineExe;
        if (Program.IsDarner(saved.EngineExe)) Write("Darner cache: " + Path.Combine(ProjectStorage.FindRoot(Program.RuntimeDir), "launcher-data", "cache", "darner") + ". All caches, saves and runtime files stay in the selected project data folder.");
        projectFolder.Text = ProjectStorage.FindRoot(Program.StateDir);
        pareto.Checked = saved.ParetoResidency; recordPipelines.Checked = saved.RecordPipelines; console.Checked = saved.SeriesS;
        rayTracing.Checked = saved.RayTracing;
        quality.Checked = saved.Quality; smoothMotion.Checked = saved.SmoothMotion;
        resolution.SelectedItem = saved.RenderHeight.ToString();
        if (resolution.SelectedIndex < 0) resolution.SelectedItem = "540";
        adapter.Text = saved.Adapter;
        upstreamDefaults.Checked = saved.UpstreamDefaults;
        upstreamDefaults.CheckedChanged += (_, _) => RefreshEngineControls();
        engine.TextChanged += (_, _) => RefreshEngineControls();
        RefreshEngineControls();
        if (NvidiaPreset.IsModern(saved.EngineExe)) Write("Upstream startup uses the engine's play command and saved F1 settings. Install NVIDIA DLSS once for default DLSS Quality. Runtime cache, saves, NVIDIA files and F1 settings use your selected project data folder. Manual tuning below applies when upstream startup is unchecked.");
        status.Text = File.Exists(engine.Text) ? "Engine found · Ready to inspect or launch" : "Engine not built · Select Build engine to compile Darner";
        Write("Engine updates and rollback affect this project only. Launcher updates come separately from GitHub Releases.");
        Write("An EXE alone may be insufficient: game archives, DLLs and package metadata must be supplied separately.");
        RefreshUpdateStatus();
        activityTimer.Tick += (_, _) => RefreshTaskStatus();
        FormClosed += (_, _) => activityTimer.Dispose();
        outputTimer.Tick += (_, _) => DrainOutput();
        FormClosed += (_, _) => outputTimer.Dispose();
        if (checkOnOpen) Shown += async (_, _) =>
        {
            try { await UpdateEngine("Check"); }
            catch (Exception error) { Write("Update check failed: " + error.Message); }
            await CheckLauncherUpdate();
        };
        FormClosing += (_, e) =>
        {
            if (busy) { e.Cancel = true; Write("A task is running. Wait for it to finish, or use Stop when available."); return; }
            try { Current().Save(); } catch (Exception error) { Write(error.Message); }
        };
    }

    Control PathRow(string label, TextBox field, string title, bool folder = false)
    {
        var panel = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = field == projectFolder ? 3 : 2, Margin = new Padding(0, 0, 0, 10) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        if (field == projectFolder) panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Color.FromArgb(153, 166, 185), Margin = new Padding(0, 0, 0, 5) }, 0, 0);
        panel.SetColumnSpan(panel.GetControlFromPosition(0, 0)!, field == projectFolder ? 3 : 2);
        field.Dock = DockStyle.Fill; field.BackColor = Color.FromArgb(39, 46, 60); field.ForeColor = ForeColor; field.BorderStyle = BorderStyle.FixedSingle;
        field.Margin = new Padding(0, 4, 8, 0);
        panel.Controls.Add(field, 0, 1);
        var browse = ActionButton("Browse…", () =>
        {
            if (folder)
            {
                using var directory = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
                if (Directory.Exists(field.Text)) directory.SelectedPath = field.Text;
                if (directory.ShowDialog(this) == DialogResult.OK) field.Text = directory.SelectedPath;
                return Task.CompletedTask;
            }
            using var dialog = new OpenFileDialog { Title = title, Filter = "Executable (*.exe)|*.exe", CheckFileExists = true };
            if (File.Exists(field.Text)) dialog.FileName = field.Text;
            if (dialog.ShowDialog(this) == DialogResult.OK) field.Text = dialog.FileName;
            return Task.CompletedTask;
        });
        panel.Controls.Add(browse, 1, 1);
        if (field == projectFolder) panel.Controls.Add(ActionButton("Apply folder", ChangeProjectFolder), 2, 1);
        actions.Add(field);
        return panel;
    }

    internal void ShowFolderSettings()
    {
        var viewport = projectFolder.Parent!.Parent!.Parent as ScrollableControl;
        viewport?.ScrollControlIntoView(projectFolder.Parent);
        projectFolder.Focus();
    }

    internal bool FolderControlsEditable => !projectFolder.ReadOnly && actions.OfType<Button>().Any(b => b.Text == "Apply folder" && b.Enabled);
    internal void PreviewFolderSettings()
    {
        game.Text = @"E:\Games\YourGame\game.exe";
        projectFolder.Text = @"E:\DarnerData";
        engine.Text = @"E:\DarnerData\Engine\versions\your-build\darner.exe";
        ShowFolderSettings();
    }

    Button ActionButton(string text, Func<Task> action, bool primary = false)
    {
        var button = new DarkButton { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(10, 5, 10, 5), BackColor = primary ? Color.FromArgb(117, 222, 185) : Color.FromArgb(43, 51, 67), ForeColor = primary ? Color.FromArgb(18, 31, 29) : ForeColor, Margin = new Padding(0, 0, 8, 4) };
        button.BackColor = text switch
        {
            "Preload shaders + play" => Color.FromArgb(79, 156, 226),
            "Warm used pipelines" => Color.FromArgb(173, 141, 222),
            "Build engine" => Color.FromArgb(222, 170, 83),
            "Stop" => Color.FromArgb(222, 103, 113),
            "Folders / paths" => Color.FromArgb(79, 156, 226),
            _ => button.BackColor
        };
        if (text is "Preload shaders + play" or "Warm used pipelines" or "Build engine" or "Stop" or "Folders / paths") button.ForeColor = Color.FromArgb(15, 23, 33);
        button.FlatAppearance.MouseOverBackColor = ControlPaint.Light(button.BackColor, .15f);
        button.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(button.BackColor, .1f);
        button.FlatAppearance.BorderSize = 0;
        button.Click += async (_, _) => { try { await action(); } catch (Exception e) { Write("ERROR: " + e.Message); status.Text = "Task failed · See session output"; } };
        actions.Add(button);
        return button;
    }

    Settings Current() => new() { GameExe = game.Text.Trim(), EngineExe = engine.Text.Trim(), UpstreamDefaults = upstreamDefaults.Checked, ParetoResidency = pareto.Checked, RecordPipelines = recordPipelines.Checked, SeriesS = console.Checked, RayTracing = rayTracing.Checked, Quality = quality.Checked, SmoothMotion = smoothMotion.Checked, RenderHeight = int.TryParse(resolution.Text, out var height) ? height : 540, Adapter = adapter.Text.Trim() };

    async Task CheckLauncherUpdate()
    {
        if (busy) return;
        SetBusy(true);
        launcherRelease = null;
        launcherUpdateStatus.Text = "Checking launcher releases on GitHub…";
        try
        {
            launcherRelease = await LauncherUpdates.Check();
            launcherUpdateStatus.Text = launcherRelease is null ? "Launcher " + PortableLayout.Version + " · No newer published Darner Builder release found" : "Launcher update available: " + launcherRelease.Version + " · Select Update launcher";
        }
        catch (Exception error) { launcherUpdateStatus.Text = "Launcher update check unavailable · You can keep using this version"; Write("Launcher update check: " + error.Message); }
        finally { SetBusy(false); }
    }

    async Task InstallLauncherUpdate()
    {
        if (busy || launcherRelease is null) return;
        var release = launcherRelease;
        SetBusy(true);
        launcherUpdateStatus.Text = "Downloading and verifying launcher " + release.Version + "…";
        try
        {
            var staged = await LauncherUpdates.Download(release);
            Current().Save();
            LauncherUpdates.Schedule(staged, release.Sha256);
            SetBusy(false);
            Close();
        }
        catch (Exception error) { launcherUpdateStatus.Text = "Launcher update failed · Current launcher retained"; Write(error.Message); SetBusy(false); }
    }

    void Write(string text)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Write(text)); return; }
        var line = $"[{DateTime.Now:HH:mm:ss}] {text}";
        if (log.TextLength > 300_000) log.Clear();
        log.AppendText(line + Environment.NewLine);
        log.ScrollToCaret();
        lock (logLock) logFile?.WriteLine(line);
    }

    async Task VerifyHash()
    {
        if (!File.Exists(game.Text.Trim())) throw new FileNotFoundException("Choose an existing game EXE.");
        SetBusy(true);
        try
        {
            var path = game.Text.Trim();
            Write("Hashing " + path);
            var hash = await Task.Run(() => { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant(); });
            Write("SHA-256: " + hash);
            status.Text = "SHA-256 calculated · Compare with a trusted value of your choice";
        }
        finally { SetBusy(false); }
    }

    async Task RunEngine(string command)
    {
        EnsureProjectFolderApplied();
        var settings = Current();
        if (command is ("run" or "preload" or "warm") && Process.GetProcessesByName("darner").Length != 0) throw new InvalidOperationException("Close the running Darner game or preparation task first.");
        if (!Directory.Exists(Program.RuntimeDir)) throw new DirectoryNotFoundException("The selected project data folder is unavailable. Reconnect its drive and reopen this launcher.");
        if (!File.Exists(settings.GameExe)) throw new FileNotFoundException("Choose an existing game EXE.");
        if (!File.Exists(settings.EngineExe)) throw new FileNotFoundException("Darner engine is missing. Select Build engine first.");
        if (Path.GetFullPath(settings.GameExe).Equals(Path.GetFullPath(settings.EngineExe), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Select distinct game and VIctory-NVIDIA executables.");
        settings.Save();
        var start = Program.EngineCommand(settings, command);
        if (command == "run" && settings.SmoothMotion && !(settings.UpstreamDefaults && NvidiaPreset.IsModern(settings.EngineExe)))
        {
            var folder = Path.Combine(Program.StateDir, "smooth-motion"); Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, "victory_sm.exe");
            bool same = false;
            if (File.Exists(copy))
            {
                using var source = File.OpenRead(settings.EngineExe); using var target = File.OpenRead(copy);
                same = SHA256.HashData(source).SequenceEqual(SHA256.HashData(target));
            }
            if (!same) File.Copy(settings.EngineExe, copy, true);
            start.FileName = copy;
            Write("NVIDIA App profile executable: " + Path.Combine(ProjectStorage.FindRoot(Program.StateDir), "launcher-data", "smooth-motion", "victory_sm.exe"));
            Write("Smooth Motion must be enabled for this executable in the NVIDIA App; this option does not change driver settings.");
        }
        if (command == "run" && settings.UpstreamDefaults && NvidiaPreset.IsModern(settings.EngineExe)) Write("Launching with upstream play defaults; saved F1 settings take priority. F1 opens settings, F3 shows statistics.");
        if (command == "preload") Write("Opening this installed Darner build's native shader progress window, as in F1. Completing preload or choosing Play now launches the game; Quit returns here. Uses saved F1 settings and this project's cache.");
        preloading = command == "preload";
        try
        {
            await RunProcess(start, command == "run" ? "Game session" : command == "get-dlss" ? "NVIDIA DLSS download (official NVIDIA files, about 70 MB, stored on project drive)" : command == "warm" ? "Used pipeline warm-up" : command == "preload" ? "Darner native preload / game session" : command == "shaders" ? "Shader translation" : "Inspect EXE");
        }
        finally { preloading = false; }
    }

    async Task BuildEngine()
    {
        EnsureProjectFolderApplied();
        var script = Path.Combine(Program.Root, "Build-VIctory-NVIDIA.ps1");
        if (!File.Exists(script)) throw new FileNotFoundException("Build-VIctory-NVIDIA.ps1 is missing from the launcher folder.");
        var start = new ProcessStartInfo("powershell.exe") { WorkingDirectory = Program.Root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script }) start.ArgumentList.Add(arg);
        updateOperation = "Build";
        try
        {
            var result = await RunProcess(start, "Engine build");
            if (result == 0) { engine.Text = new Settings().EngineExe; Current().Save(); }
            else updateFeedback.Fail(cancelled ? "Build cancelled. Check updates before trying again." : "Build failed. See the log, then check for updates again.");
            RefreshUpdateStatus();
            if (result == 0) await UpdateEngine("Check");
        }
        finally { updateOperation = null; }
    }

    async Task UpdateEngine(string action)
    {
        if (busy) return;
        if (action == "Update" && !updateFeedback.CanUpdate) { Write("Check for updates first. Update engine is available only when an update or build is needed."); return; }
        EnsureProjectFolderApplied();
        var script = Path.Combine(Program.Root, "Update-VIctory-NVIDIA.ps1");
        if (!File.Exists(script)) throw new FileNotFoundException("Update-VIctory-NVIDIA.ps1 is missing from the launcher folder.");
        Current().Save();
        var start = new ProcessStartInfo("powershell.exe") { WorkingDirectory = Program.Root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-Action", action }) start.ArgumentList.Add(arg);
        if (action == "Check") updateFeedback.BeginCheck();
        updateOperation = action;
        RefreshUpdateStatus();
        try
        {
            var result = await RunProcess(start, action == "Check" ? "Update check" : action == "Rollback" ? "Engine rollback" : "Engine update");
            if (action != "Check") { engine.Text = EngineInstall.CurrentExecutable; Current().Save(); }
            if (result != 0) updateFeedback.Fail(cancelled ? "Operation cancelled. Check for updates again when ready." : "Could not complete the operation. See the session log, then check again.");
            else if (action == "Check" && !updateFeedback.ReceivedResult) updateFeedback.Fail("The check returned no version information. See the session log.");
            RefreshUpdateStatus();
            status.Text = action == "Rollback" && result == 0 ? "Rollback completed. Checking available updates..." : updateFeedback.Message;
            if (action == "Rollback" && result == 0) await UpdateEngine("Check");
        }
        catch
        {
            updateFeedback.Fail("Operation failed. See the session log, then check again.");
            RefreshUpdateStatus();
            throw;
        }
        finally { updateOperation = null; }
    }

    async Task RunSetupAction(string file, string label)
    {
        EnsureProjectFolderApplied();
        Current().Save();
        var start = new ProcessStartInfo("powershell.exe") { WorkingDirectory = Program.Root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Program.Root, file), "-ProjectRoot", Program.Root }) start.ArgumentList.Add(arg);
        await RunProcess(start, label);
    }

    void EnsureProjectFolderApplied()
    {
        if (!Path.IsPathFullyQualified(projectFolder.Text.Trim()) ||
            !Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectFolder.Text.Trim())).Equals(Path.TrimEndingDirectorySeparator(ProjectStorage.FindRoot(Program.StateDir)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Click Apply folder to save the project folder change before continuing.");
    }

    Task ChangeProjectFolder()
    {
        if (busy) return Task.CompletedTask;
        if (!Path.IsPathFullyQualified(projectFolder.Text.Trim())) throw new InvalidOperationException("Choose an absolute project data folder.");
        var destination = Path.GetFullPath(projectFolder.Text.Trim());
        var old = ProjectStorage.FindRoot(Program.StateDir);
        if (Path.TrimEndingDirectorySeparator(destination).Equals(Path.TrimEndingDirectorySeparator(old), StringComparison.OrdinalIgnoreCase)) { Write("This project data folder is already selected."); return Task.CompletedTask; }
        if (MessageBox.Show(this, "Move this project's source, installed engines, compiler files, caches, logs and saves?\n\nFrom: " + old + "\nTo: " + destination + "\n\nChoose an empty destination. Same-drive moves avoid a second full copy. Cross-drive copies are verified before the old data is removed. The launcher will close and reopen when finished.", "Move project data", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return Task.CompletedTask;
        Current().Save();
        var start = new ProcessStartInfo("powershell.exe") { WorkingDirectory = Program.Root, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Program.Root, "Move-ProjectData.ps1"), "-ProjectRoot", Program.Root, "-Destination", destination, "-LauncherExe", Environment.ProcessPath!, "-LauncherId", Environment.ProcessId.ToString(), "-StartTicks", Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks.ToString() }) start.ArgumentList.Add(arg);
        Process.Start(start);
        Close();
        return Task.CompletedTask;
    }

    async Task<int> RunProcess(ProcessStartInfo start, string task, bool saveLog = true)
    {
        var exitCode = -1;
        cancelled = false;
        pendingOutput.Clear();
        SetBusy(true);
        if (updateOperation is not null)
        {
            taskClock.Restart();
            taskStage = updateOperation == "Check" ? "Checking latest version..." : "Preparing " + task.ToLowerInvariant() + "...";
            taskProgress.Visible = true;
            taskProgress.Style = ProgressBarStyle.Marquee;
            activityTimer.Start();
        }
        try
        {
            if (saveLog)
            {
                Directory.CreateDirectory(Path.Combine(Program.StateDir, "logs"));
                logFile = new StreamWriter(Path.Combine(Program.StateDir, "logs", $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.log")) { AutoFlush = true };
            }
            Write(task + " starting");
            status.Text = task + " running…";
            process = new Process { StartInfo = start };
            process.Start();
            // A hidden inherited console can look interactive to the native
            // engine and leave it waiting for an unseen first-run question.
            // A closed pipe selects its documented noninteractive path.
            if (start.RedirectStandardInput) process.StandardInput.Close();
            stop.Enabled = saveLog;
            outputTimer.Start();
            var stdout = Task.Run(() => Pump(process.StandardOutput));
            var stderr = Task.Run(() => Pump(process.StandardError));
            await Task.WhenAll(process.WaitForExitAsync(), stdout, stderr);
            var code = process.ExitCode;
            exitCode = code;
            DrainOutput(true);
            status.Text = cancelled ? $"{task} stopped" + (preloading ? " · Completed cache entries retained" : "") : $"{task} exited with code {code}";
            Write(status.Text);
            return code;
        }
        finally
        {
            outputTimer.Stop();
            DrainOutput(true);
            activityTimer.Stop();
            taskClock.Stop();
            if (updateOperation is not null)
            {
                taskProgress.Style = ProgressBarStyle.Continuous;
                taskProgress.Value = exitCode == 0 ? 100 : 0;
            }
            process?.Dispose(); process = null;
            lock (logLock) { logFile?.Dispose(); logFile = null; }
            stop.Text = "Stop";
            SetBusy(false);
        }
    }

    async Task Pump(StreamReader reader)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            lock (logLock) logFile?.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}");
            pendingOutput.Add(line);
        }
    }

    void DrainOutput(bool finishing = false)
    {
        var visible = new List<string>();
        foreach (var line in pendingOutput.Drain(finishing ? 2001 : 150))
        {
            if (updateOperation is not null && UpdateSignal.TryRead(line, out var signal))
            {
                if (signal!.Kind == "availability") { updateFeedback.Apply(signal); RefreshUpdateStatus(); }
                else taskStage = signal.Message;
                RefreshTaskStatus();
                visible.Add(signal.Message);
                continue;
            }
            if (updateOperation is not null && line.TrimStart().StartsWith("Compiling darner ", StringComparison.Ordinal))
            {
                taskStage = "Compiling / optimizing / linking Darner. This stage can be quiet for several minutes.";
                RefreshTaskStatus();
            }
            visible.Add(line);
        }
        if (visible.Count == 0) return;
        if (log.TextLength > 300_000) log.Clear();
        log.AppendText(string.Join(Environment.NewLine, visible.Select(line => $"[{DateTime.Now:HH:mm:ss}] {line}")) + Environment.NewLine);
        log.ScrollToCaret();
    }

    async Task Stop()
    {
        if (process is { HasExited: false })
        {
            var message = preloading ? "Stop Darner and its child processes? Completed cache entries are kept. If the game has started, unsaved game progress will be lost." : updateOperation is null ? "Stop this task and its child processes? Unsaved game progress will be lost." : updateOperation == "Check" ? "Cancel the update check?" : "Cancel this operation? Work in the current compilation step may need to be repeated. Installed engine versions are retained.";
            if (MessageBox.Show(this, message, "Stop task", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await CancelProcess();
        }
    }

    async Task CancelProcess()
    {
        var running = process;
        if (running is null || running.HasExited) return;
        cancelled = true;
        stop.Enabled = false;
        stop.Text = "Stopping…";
        status.Text = "Stopping task and its compiler processes…";
        Write(status.Text);
        try { await Task.Run(() => { if (!running.HasExited) running.Kill(true); }); }
        catch (InvalidOperationException) { /* Process finished while cancelling. */ }
        catch { if (process is not null) { stop.Text = "Stop"; stop.Enabled = true; } throw; }
    }

    internal async Task VerifyPreloadCancellation()
    {
        var marker = Path.Combine(Program.StateDir, "cancel-test-" + Guid.NewGuid().ToString("N") + ".txt");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        start.ArgumentList.Add("--mock-flood"); start.ArgumentList.Add(marker);
        var ticks = 0;
        using var heartbeat = new System.Windows.Forms.Timer { Interval = 30 };
        heartbeat.Tick += (_, _) => ticks++;
        heartbeat.Start();
        preloading = true;
        var task = RunProcess(start, "Synthetic preload cancellation test");
        int childId = 0;
        try
        {
            var began = Stopwatch.StartNew();
            while (!File.Exists(marker) && began.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(50);
            childId = int.Parse(File.ReadAllText(marker));
            await Task.Delay(350);
            if (ticks < 2 || !stop.Enabled) throw new Exception("Preload output blocked the UI or disabled Stop.");
            await CancelProcess();
            await task.WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                using var child = Process.GetProcessById(childId);
                if (!child.HasExited && !await Task.Run(() => child.WaitForExit(2000))) throw new Exception("Stop left a compiler child running.");
            }
            catch (ArgumentException) { /* Child was already removed. */ }
            if (!cancelled || busy || stop.Enabled || !status.Text.Contains("stopped")) throw new Exception("Cancellation did not return the UI to a stopped state.");
        }
        finally
        {
            if (process is { HasExited: false }) await CancelProcess();
            if (childId != 0)
            {
                try { using var child = Process.GetProcessById(childId); if (!child.HasExited) child.Kill(true); }
                catch (ArgumentException) { }
            }
            preloading = false;
            File.Delete(marker);
        }
    }

    void RefreshEngineControls()
    {
        bool modern;
        try { modern = NvidiaPreset.IsModern(engine.Text.Trim()); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { modern = false; }
        resolution.Enabled = !busy && !modern;
        resolution.Visible = !modern;
        resolutionDefault.Visible = modern;
        rayTracing.Enabled = !busy && !modern;
        upstreamDefaults.Enabled = !busy && modern;
        var manual = !busy && !(modern && upstreamDefaults.Checked);
        foreach (var control in new Control[] { pareto, recordPipelines, console, quality, smoothMotion }) control.Enabled = manual;
        adapter.Enabled = true; adapter.ReadOnly = !manual;
    }

    void SetBusy(bool value)
    {
        busy = value;
        foreach (var control in actions)
            if (control is TextBox field) field.ReadOnly = value;
            else control.Enabled = !value;
        RefreshEngineControls();
        RefreshUpdateStatus();
        launcherUpdateButton.Enabled = !value && launcherRelease is not null;
        stop.Enabled = false;
        UseWaitCursor = value && updateOperation == "Check";
    }

    void RefreshTaskStatus()
    {
        if (busy && updateOperation is not null)
            status.Text = $"{taskStage}\nElapsed {taskClock.Elapsed:hh\\:mm\\:ss} · process is running";
    }

    void RefreshUpdateStatus()
    {
        updateButton.Enabled = !busy && updateFeedback.CanUpdate;
        updateBanner.ForeColor = updateFeedback.Availability switch
        {
            UpdateAvailability.Current => Color.FromArgb(117, 222, 185),
            UpdateAvailability.Available => Color.FromArgb(244, 199, 126),
            UpdateAvailability.Unavailable => Color.FromArgb(255, 157, 157),
            _ => Color.FromArgb(198, 212, 228)
        };
        updateBanner.Text = updateFeedback.Availability switch
        {
            UpdateAvailability.Current => "UP TO DATE · No engine update needed",
            UpdateAvailability.Available => "UPDATE AVAILABLE · Select Update engine to install",
            UpdateAvailability.Unavailable => "UPDATE STATUS UNAVAILABLE · See the message below",
            _ => updateOperation == "Check" ? "CHECKING FOR UPDATES..." : "Check for updates to see whether a new build is available"
        };
        if (busy && updateOperation is "Update" or "Build") updateBanner.Text = "INSTALLING ENGINE · See progress below";
        version.Text = EngineInstall.VersionLabel + (string.IsNullOrEmpty(updateFeedback.Latest) ? "" : "    Latest checked: " + updateFeedback.Latest[..Math.Min(12, updateFeedback.Latest.Length)]);
    }

    internal void PreviewUpdateState(string state)
    {
        activityTimer.Stop(); taskClock.Reset(); updateOperation = null; SetBusy(false);
        var available = state == "available";
        var current = EngineInstall.VersionLabel.Split(": ").Last();
        updateFeedback.Apply(new UpdateSignal { Kind = "availability", State = state == "building" ? "available" : state, Message = state == "failed" ? "The update check failed. Check your connection and try again." : available ? "A new build is available." : "Your installed engine matches upstream.", Latest = state == "current" ? current : "123456789abc", Installed = current });
        if (state == "building")
        {
            updateOperation = "Update"; SetBusy(true); taskClock.Start();
            taskStage = "Compiling / optimizing / linking Darner. This stage can be quiet for several minutes.";
            taskProgress.Visible = true; taskProgress.Style = ProgressBarStyle.Marquee; RefreshTaskStatus();
        }
        else status.Text = updateFeedback.Message;
        RefreshUpdateStatus();
    }

    internal bool UpdateButtonEnabled => updateButton.Enabled;
    internal bool ProgressIsActive => taskProgress.Visible && taskProgress.Style == ProgressBarStyle.Marquee;
    internal bool ProjectFolderLocked => projectFolder.ReadOnly;
}

