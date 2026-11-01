using System.Text.Json;
using System.Threading.Channels;
using Creoteca.Generation.Llm;

namespace Creoteca.Generation.Jobs;

public sealed record JobRecord(
    string Id,
    string Kind,
    string Title,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    List<string> Log,
    string? ResultJson,
    string? Error);

public sealed class JobContext(Action<string> log)
{
    public void Log(string message) => log(message);
}

public sealed class JobStore(string root)
{
    static readonly JsonSerializerOptions Json = new(PromptJson.Options) { WriteIndented = true };
    readonly Lock gate = new();

    public string Root { get; } = root;

    public JobRecord Create(string kind, string title)
    {
        var now = DateTimeOffset.UtcNow;
        var job = new JobRecord($"{now:yyyyMMdd-HHmmss}-{kind}-{Guid.NewGuid().ToString("N")[..6]}", kind, title, "queued", now, null, null, [], null, null);
        Save(job);
        return job;
    }

    public void Save(JobRecord job)
    {
        lock (gate)
        {
            Directory.CreateDirectory(Root);
            var path = Path.Combine(Root, $"{job.Id}.json");
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(job, Json));
            File.Move(temp, path, true);
        }
    }

    public JobRecord Load(string id)
    {
        lock (gate)
            return JsonSerializer.Deserialize<JobRecord>(File.ReadAllText(Path.Combine(Root, $"{id}.json")), Json)!;
    }

    public IReadOnlyList<JobRecord> List()
    {
        if (!Directory.Exists(Root))
            return [];
        return Directory.GetFiles(Root, "*.json")
            .Select(f => Load(Path.GetFileNameWithoutExtension(f)))
            .OrderByDescending(j => j.CreatedAt)
            .ToList();
    }

    public void MarkInterrupted()
    {
        foreach (var job in List().Where(j => j.Status is "queued" or "running"))
            Save(job with { Status = "interrupted", FinishedAt = DateTimeOffset.UtcNow, Error = "The server stopped before the job finished" });
    }
}

public sealed class JobQueue(JobStore store, int concurrency)
{
    readonly Channel<(string Id, Func<JobContext, Task<object?>> Work)> channel = Channel.CreateUnbounded<(string, Func<JobContext, Task<object?>>)>();

    public JobStore Store { get; } = store;

    public JobRecord Enqueue(string kind, string title, Func<JobContext, Task<object?>> work)
    {
        var job = Store.Create(kind, title);
        channel.Writer.TryWrite((job.Id, work));
        return job;
    }

    public Task RunAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(Enumerable.Range(0, concurrency).Select(_ => WorkAsync(cancellationToken)));

    async Task WorkAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var (id, work) in channel.Reader.ReadAllAsync(cancellationToken))
                await ExecuteAsync(id, work);
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task ExecuteAsync(string id, Func<JobContext, Task<object?>> work)
    {
        var job = Store.Load(id) with { Status = "running", StartedAt = DateTimeOffset.UtcNow };
        Store.Save(job);
        var gate = new Lock();
        var context = new JobContext(message =>
        {
            lock (gate)
            {
                job.Log.Add(message);
                Store.Save(job);
            }
        });

        try
        {
            var result = await Task.Run(() => work(context));
            lock (gate)
                job = job with { Status = "succeeded", FinishedAt = DateTimeOffset.UtcNow, ResultJson = result is null ? null : JsonSerializer.Serialize(result, PromptJson.Options) };
        }
        catch (Exception e)
        {
            lock (gate)
                job = job with { Status = "failed", FinishedAt = DateTimeOffset.UtcNow, Error = $"{e.GetType().Name}: {e.Message}" };
        }
        Store.Save(job);
    }
}
