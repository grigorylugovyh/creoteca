using System.Text.Json;
using Creoteca.Generation.Llm;

namespace Creoteca.Generation.Runs;

public sealed record AttemptRecord(int Attempt, long LatencyMs, long InputTokens, long OutputTokens, decimal Cost, string CostSource, bool ParseOk, string? ParseError, IReadOnlyList<string> Errors);

public sealed record RunRecord(
    int SchemaVersion,
    string RunId,
    string Stage,
    string PromptName,
    int PromptVersion,
    string Model,
    double Temperature,
    DateTimeOffset StartedAt,
    string Status,
    decimal TotalCost,
    List<AttemptRecord> Attempts,
    string? EditedFrom = null);

public sealed class RunStore(string root)
{
    public const int SchemaVersion = 1;

    static readonly JsonSerializerOptions Json = new(JsonReply.Options) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Root { get; } = root;

    public RunWriter Start(string stage, string promptName, int promptVersion, string model, double temperature, object input)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var runId = $"{startedAt:yyyyMMdd-HHmmss}-{stage.ToLowerInvariant()}-{Guid.NewGuid().ToString("N")[..6]}";
        var dir = Path.Combine(Root, runId);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "input.json"), JsonSerializer.Serialize(input, Json));
        var record = new RunRecord(SchemaVersion, runId, stage, promptName, promptVersion, model, temperature, startedAt, "running", 0, []);
        var writer = new RunWriter(dir, record);
        writer.Save();
        return writer;
    }

    public RunRecord Load(string runId) =>
        JsonSerializer.Deserialize<RunRecord>(File.ReadAllText(Path.Combine(Root, runId, "run.json")), Json)!;

    public string SaveEdited(string runId, object output)
    {
        var original = Load(runId);
        var startedAt = DateTimeOffset.UtcNow;
        var editedId = $"{startedAt:yyyyMMdd-HHmmss}-{original.Stage.ToLowerInvariant()}-{Guid.NewGuid().ToString("N")[..6]}";
        var dir = Path.Combine(Root, editedId);
        Directory.CreateDirectory(dir);
        File.Copy(Path.Combine(Root, runId, "input.json"), Path.Combine(dir, "input.json"));
        var writer = new RunWriter(dir, original with
        {
            RunId = editedId,
            Model = "human",
            StartedAt = startedAt,
            Status = "edited",
            TotalCost = 0,
            Attempts = [],
            EditedFrom = runId,
        });
        writer.WriteFile("output.json", JsonSerializer.Serialize(output, Json));
        writer.Save();
        return editedId;
    }

    public T LoadOutput<T>(string runId) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Root, runId, "output.json")), Json)
        ?? throw new InvalidOperationException($"Run {runId} has no output");

    public T LoadInput<T>(string runId, string property) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, runId, "input.json"))).RootElement.GetProperty(property).Deserialize<T>(Json)
        ?? throw new InvalidOperationException($"Run {runId} input has no {property}");

    public IReadOnlyList<RunRecord> List() =>
        Directory.Exists(Root)
            ? Directory.GetDirectories(Root)
                .Where(d => File.Exists(Path.Combine(d, "run.json")))
                .Select(d => Load(Path.GetFileName(d)))
                .OrderBy(r => r.StartedAt)
                .ToList()
            : [];

    public sealed class RunWriter(string directory, RunRecord record)
    {
        public string Directory { get; } = directory;

        public RunRecord Record { get; private set; } = record;

        public void AddAttempt(string prompt, LlmReply reply, bool parseOk, string? parseError, IReadOnlyList<string> errors)
        {
            var number = Record.Attempts.Count + 1;
            File.WriteAllText(Path.Combine(Directory, $"attempt-{number}.prompt.md"), prompt);
            File.WriteAllText(Path.Combine(Directory, $"attempt-{number}.response.txt"), reply.Text);
            Record.Attempts.Add(new AttemptRecord(number, (long)reply.Latency.TotalMilliseconds, reply.InputTokens, reply.OutputTokens, reply.Cost, reply.CostSource, parseOk, parseError, errors));
            Record = Record with { TotalCost = Record.Attempts.Sum(a => a.Cost) };
            Save();
        }

        public void WriteFile(string name, string content) => File.WriteAllText(Path.Combine(Directory, name), content);

        public void Complete(bool success, object? output)
        {
            if (output is not null)
                WriteFile("output.json", JsonSerializer.Serialize(output, Json));
            Record = Record with { Status = success ? "succeeded" : "failed" };
            Save();
        }

        internal void Save()
        {
            var path = Path.Combine(Directory, "run.json");
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Record, Json));
            File.Move(temp, path, true);
        }
    }
}
