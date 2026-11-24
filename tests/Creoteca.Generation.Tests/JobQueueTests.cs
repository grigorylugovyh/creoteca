using Creoteca.Generation.Jobs;

namespace Creoteca.Generation.Tests;

public class JobQueueTests
{
    static string Root() => Path.Combine(Path.GetTempPath(), $"creoteca-jobs-{Guid.NewGuid():N}");

    static async Task<JobRecord> WaitFor(JobStore store, string id, string status)
    {
        for (var i = 0; i < 200; i++)
        {
            var job = store.Load(id);
            if (job.Status == status)
                return job;
            await Task.Delay(25);
        }
        throw new TimeoutException($"Job {id} is {store.Load(id).Status}, expected {status}");
    }

    [Fact]
    public async Task RunsJobAndStoresResultAndLog()
    {
        var store = new JobStore(Root());
        var queue = new JobQueue(store, 1);
        using var cts = new CancellationTokenSource();
        var worker = queue.RunAsync(cts.Token);

        var job = queue.Enqueue("render", "Рендер vk", async context =>
        {
            context.Log("кадры 1–450");
            await Task.Delay(10);
            return new { files = 1 };
        });
        var done = await WaitFor(store, job.Id, "succeeded");

        Assert.Equal("render", done.Kind);
        Assert.Equal(["кадры 1–450"], done.Log);
        Assert.Contains("\"files\":1", done.ResultJson);
        Assert.NotNull(done.FinishedAt);
        cts.Cancel();
        await worker;
    }

    [Fact]
    public async Task FailedJobKeepsError()
    {
        var store = new JobStore(Root());
        var queue = new JobQueue(store, 1);
        using var cts = new CancellationTokenSource();
        var worker = queue.RunAsync(cts.Token);

        var job = queue.Enqueue("generate", "Генерация", _ => throw new InvalidOperationException("модель недоступна"));
        var done = await WaitFor(store, job.Id, "failed");

        Assert.Contains("модель недоступна", done.Error);
        cts.Cancel();
        await worker;
    }

    [Fact]
    public async Task JobsRunInParallelUpToConcurrency()
    {
        var store = new JobStore(Root());
        var queue = new JobQueue(store, 2);
        using var cts = new CancellationTokenSource();
        var worker = queue.RunAsync(cts.Token);
        var gate = new TaskCompletionSource();
        var running = 0;
        var peak = 0;

        var jobs = Enumerable.Range(0, 3).Select(i => queue.Enqueue("lab", $"#{i}", async _ =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref peak, now);
            await gate.Task;
            Interlocked.Decrement(ref running);
            return null;
        })).ToList();
        for (var i = 0; i < 400 && Volatile.Read(ref running) < 2; i++)
            await Task.Delay(25);
        Assert.True(Volatile.Read(ref running) == 2, $"{running} jobs started within 10 s, expected 2");
        Assert.Equal("queued", store.Load(jobs[2].Id).Status);
        gate.SetResult();
        foreach (var job in jobs)
            await WaitFor(store, job.Id, "succeeded");

        Assert.Equal(2, peak);
        cts.Cancel();
        await worker;
    }

    [Fact]
    public void InterruptedJobsAreMarkedOnStart()
    {
        var root = Root();
        var store = new JobStore(root);
        var job = store.Create("render", "Рендер");
        store.Save(job with { Status = "running" });

        var reopened = new JobStore(root);
        reopened.MarkInterrupted();

        Assert.Equal("interrupted", reopened.Load(job.Id).Status);
        Assert.Single(reopened.List());
    }

    static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = target) < value && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
