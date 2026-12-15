using Xunit;

namespace AntennaLive.Audio.Tests;

// Match the device's single dedicated consumer. Create the task, delegates
// and worker thread outside the measured interval, then count every block.
internal static class RenderProbe
{
    public static Task<long> MeasureAsync(Action warmUp, Action render) =>
        Task.Factory.StartNew(() =>
        {
            warmUp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            render();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}

public sealed class RenderProbeTests
{
    [Fact]
    public async Task DetectsAnAllocationInTheMeasuredCallback()
    {
        byte[]? allocated = null;
        long bytes = await RenderProbe.MeasureAsync(() => { }, () => allocated = new byte[1024]);
        Assert.NotNull(allocated);
        Assert.True(bytes >= allocated.Length);
    }
}
