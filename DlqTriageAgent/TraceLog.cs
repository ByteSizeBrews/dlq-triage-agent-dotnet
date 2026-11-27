using System.Text.Json;

namespace DlqTriageAgent;

// Writes request/response bodies to the console and a .jsonl file (one JSON object per line).
// Pass request and response bodies only, never headers: they can carry credentials.
public sealed class TraceLog : IDisposable
{
    private readonly StreamWriter _file;

    public TraceLog(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _file = new StreamWriter(path, append: false) { AutoFlush = true };
    }

    public void Write(string kind, string bodyJson)
    {
        // Parse first: a body that isn't valid JSON should fail loudly here, not corrupt the trace.
        using var body = JsonDocument.Parse(bodyJson);
        var line = JsonSerializer.Serialize(new
        {
            ts = DateTimeOffset.UtcNow,
            kind,
            body = body.RootElement,
        });

        _file.WriteLine(line);
        Console.WriteLine($"[{kind}] {line}");
    }

    public void Dispose() => _file.Dispose();
}
