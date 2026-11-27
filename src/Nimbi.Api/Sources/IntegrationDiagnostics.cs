using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nimbi.Api.Libraries;

namespace Nimbi.Api.Sources;

public sealed class IntegrationDiagnostics(NimbiDataPaths paths, ILogger<IntegrationDiagnostics> logger)
{
    private const long MaxBytes = 512 * 1024;
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private readonly object _gate = new();
    private bool _writeFailed;
    public string DirectoryPath { get; } = Path.Combine(paths.DataDirectory, "logs");

    public Attempt Start(string provider, string trigger)
    {
        var attempt = new Attempt(this, provider, trigger);
        attempt.Record("started");
        return attempt;
    }

    private void Append(Entry entry)
    {
        var line = JsonSerializer.Serialize(entry, Json) + "\n";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                var path = Path.Combine(DirectoryPath, "integrations.jsonl");
                var file = new FileInfo(path);
                if (file.Exists && file.Length + Utf8.GetByteCount(line) > MaxBytes)
                    File.Move(path, Path.Combine(DirectoryPath, "integrations.previous.jsonl"), overwrite: true);

                var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
                if (!OperatingSystem.IsWindows())
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using var writer = new StreamWriter(path, Utf8, options);
                writer.Write(line);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (_writeFailed) return;
                _writeFailed = true;
                logger.LogWarning("Could not write the local integration log ({ErrorType}).", error.GetType().Name);
            }
        }
    }

    public sealed class Attempt
    {
        private readonly IntegrationDiagnostics _sink;
        private readonly string _provider, _trigger;
        private readonly string _id = Guid.NewGuid().ToString("N");
        private readonly long _started = Stopwatch.GetTimestamp();

        internal Attempt(IntegrationDiagnostics sink, string provider, string trigger) =>
            (_sink, _provider, _trigger) = (sink, provider, trigger);

        // Only pass fixed app-defined codes, exception type names, and aggregate counters.
        public void Record(string stage, string? code = null, int? status = null,
            int? read = null, int? total = null, int? added = null, int? updated = null) =>
            _sink.Append(new Entry(DateTimeOffset.UtcNow, _provider, _trigger, _id, stage,
                (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds, code, status, read, total, added, updated));
    }

    private sealed record Entry(DateTimeOffset Time, string Provider, string Trigger, string AttemptId,
        string Stage, long ElapsedMs, string? Code, int? Status, int? Read, int? Total, int? Added, int? Updated);
}
