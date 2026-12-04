using System.Collections.Concurrent;

namespace NvidiaLauncher;

// Bound screen updates independently of the full session log on disk.
internal sealed class ProcessOutput
{
    readonly ConcurrentQueue<string> lines = new();
    long skipped;
    internal void Add(string line)
    {
        lines.Enqueue(line);
        while (lines.Count > 2000 && lines.TryDequeue(out _)) Interlocked.Increment(ref skipped);
    }
    internal List<string> Drain(int limit = 150)
    {
        var result = new List<string>();
        var count = Interlocked.Exchange(ref skipped, 0);
        if (count > 0) result.Add($"{count} output lines omitted from the screen to keep controls responsive; full output is in the session log.");
        while (result.Count < limit && lines.TryDequeue(out var line)) result.Add(line);
        return result;
    }
    internal void Clear() { while (lines.TryDequeue(out _)) { } Interlocked.Exchange(ref skipped, 0); }
}
