using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NvidiaLauncher;

internal static class NvidiaPreset
{
    internal static bool IsModern(string engine) => File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(engine))!, "nvidia-launcher-format.txt"))
        && File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(engine))!, "nvidia-launcher-format.txt")).Trim() == "foxhound";

    internal static void Apply(ProcessStartInfo start, Settings settings)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(settings.EngineExe))!;
        if (settings.ParetoResidency)
        {
            var json = File.ReadAllText(Path.Combine(folder, "nvidia-preset.json"));
            if (json.Length > 65536) throw new InvalidOperationException("Invalid NVIDIA preset file.");
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? throw new InvalidOperationException("NVIDIA preset is missing. Build the engine first.");
            foreach (var entry in values)
            {
                if (!Regex.IsMatch(entry.Key, "^VICTORY_[A-Z0-9_]+$") || entry.Key is "VICTORY_HOME" or "VICTORY_GAME_DIR" or "VICTORY_CACHE_DIR" or "VICTORY_DATA_DIR" or "VICTORY_CONFIG" or "VICTORY_TEST_TITLES" || entry.Value.Length > 128)
                    throw new InvalidOperationException("Unsupported NVIDIA preset entry.");
                start.Environment[entry.Key] = entry.Value;
            }
        }
        var modern = IsModern(settings.EngineExe);
        if (modern)
        {
            // The new renderer removed render-scale/composition switches and
            // the external RT hash list. Use its native console sizes.
            if (!settings.SeriesS) start.Environment["VICTORY_NATIVE_1440P"] = "1";
        }
        else
        {
        var outputHeight = settings.SeriesS ? 1080 : 2160;
        if (!new[] { 480, 540, 720, 1080, 1440, 2160 }.Contains(settings.RenderHeight) || settings.RenderHeight > outputHeight)
            throw new InvalidOperationException("Choose a render height no higher than the console profile's output.");
        if (settings.SeriesS && settings.RenderHeight == 1080)
            throw new InvalidOperationException("Upstream reports Series S at 1080p fails. Select 720p or lower, or use Series X.");
        start.Environment["VICTORY_RENDER_SCALE"] = ((decimal)settings.RenderHeight / outputHeight).ToString("0.####", CultureInfo.InvariantCulture);
        if (settings.RenderHeight < outputHeight) start.Environment["VICTORY_OWN_UPSCALER"] = "1";
        if (settings.SeriesS) start.Environment["VICTORY_COMPOSE"] = "1";
        }
        if (settings.Quality)
        {
            start.Environment["VICTORY_RELAY"] = "1";
            start.Environment["VICTORY_CARD_STEPS"] = "0";
            start.Environment["VICTORY_TEXTURE_NO_WAIT"] = "0";
        }
        if (!modern && settings.RayTracing) start.Environment["VICTORY_SKIP_PIPELINES"] = "none";
        else if (!modern)
        {
            var skips = File.ReadAllText(Path.Combine(folder, "rt_off_hashes.txt")).Trim();
            if (skips.Length > 30000 || !Regex.IsMatch(skips, "^[a-fA-F0-9]{16}(,[a-fA-F0-9]{16})*$")) throw new InvalidOperationException("Missing or invalid NVIDIA ray-pass list. Build the engine first.");
            start.Environment["VICTORY_SKIP_PIPELINES"] = skips;
        }
        if (!string.IsNullOrWhiteSpace(settings.Adapter))
        {
            if (settings.Adapter.Length > 128 || settings.Adapter.Any(char.IsControl)) throw new InvalidOperationException("Invalid GPU adapter name.");
            start.Environment["VICTORY_ADAPTER"] = settings.Adapter.Trim();
        }
        if (settings.RecordPipelines) start.Environment["VICTORY_PIPELINE_BOOK"] = "1";
    }
}
