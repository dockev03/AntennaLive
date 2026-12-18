namespace AntennaLive.Supervisor;

internal sealed class RestartBudget(TimeProvider time)
{
    internal static readonly TimeSpan Delay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private const int MaximumAttempts = 3;
    private readonly Queue<long> retries = new();

    internal bool CanRetry()
    {
        long now = time.GetTimestamp();
        while (retries.TryPeek(out var oldest) && time.GetElapsedTime(oldest, now) >= Window)
            retries.Dequeue();
        return retries.Count < MaximumAttempts;
    }

    internal void RecordRetry() => retries.Enqueue(time.GetTimestamp());
}
