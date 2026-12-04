using System.Text.Json;

namespace NvidiaLauncher;

internal enum UpdateAvailability { Unknown, Available, Current, Unavailable }

internal sealed class UpdateSignal
{
    public string Kind { get; set; } = "";
    public string State { get; set; } = "";
    public string Message { get; set; } = "";
    public string Latest { get; set; } = "";
    public string Installed { get; set; } = "";

    internal static bool TryRead(string line, out UpdateSignal? signal)
    {
        signal = null;
        const string prefix = "@@DARNER@@";
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || line.Length > 8192) return false;
        try
        {
            signal = JsonSerializer.Deserialize<UpdateSignal>(line[prefix.Length..], new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return signal is not null && signal.Kind is "availability" or "phase";
        }
        catch (JsonException) { return false; }
    }
}

internal sealed class UpdateFeedback
{
    internal UpdateAvailability Availability { get; private set; }
    internal string Message { get; private set; } = "Updates have not been checked yet.";
    internal string Latest { get; private set; } = "";
    internal string Installed { get; private set; } = "";
    internal bool CanUpdate => Availability == UpdateAvailability.Available;
    internal bool ReceivedResult { get; private set; }

    internal void BeginCheck()
    {
        Availability = UpdateAvailability.Unknown;
        Message = "Checking for updates...";
        ReceivedResult = false;
    }

    internal void Apply(UpdateSignal signal)
    {
        if (signal.Kind != "availability") return;
        Availability = signal.State switch
        {
            "available" => UpdateAvailability.Available,
            "current" => UpdateAvailability.Current,
            _ => UpdateAvailability.Unavailable
        };
        Message = signal.Message;
        Latest = signal.Latest;
        Installed = signal.Installed;
        ReceivedResult = true;
    }

    internal void Fail(string message)
    {
        Availability = UpdateAvailability.Unavailable;
        Message = message;
        ReceivedResult = true;
    }
}
