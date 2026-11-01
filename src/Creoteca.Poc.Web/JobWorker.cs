using Creoteca.Generation.Jobs;

namespace Creoteca.Poc.Web;

public sealed class JobWorker(JobQueue queue) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        queue.Store.MarkInterrupted();
        return queue.RunAsync(stoppingToken);
    }
}
