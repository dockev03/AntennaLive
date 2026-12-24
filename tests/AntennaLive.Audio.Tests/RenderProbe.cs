using System.Runtime;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>
/// Tests qui mesurent les allocations du rendu : jamais en parallèle, car les allocations des tests voisins déclencheraient
/// un GC pendant la mesure (ADR-68).
/// </summary>
[CollectionDefinition(nameof(RenderProbe), DisableParallelization = true)]
public sealed class RenderProbeCollection;

// Match the device's single dedicated consumer. Create the task, delegates
// and worker thread outside the measured interval, then count every block.
internal static class RenderProbe
{
    // Marge pour le décodeur et les autres threads du test mesuré ; les octets du rendu restent tous comptés.
    private const long NoGcBudget = 64L << 20;

    public static Task<long> MeasureAsync(Action warmUp, Action render) =>
        Task.Factory.StartNew(() =>
        {
            warmUp();
            // Un GC peut fausser le compteur du thread de 7 à 8 Ko sans aucune allocation (ADR-68) : aucun pendant la mesure.
            Assert.True(GC.TryStartNoGCRegion(NoGcBudget));
            long before = GC.GetAllocatedBytesForCurrentThread();
            render();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(GCSettings.LatencyMode == GCLatencyMode.NoGCRegion, "Mesure non valable : un GC a eu lieu.");
            GC.EndNoGCRegion();
            return allocated;
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}

[Collection(nameof(RenderProbe))]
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
