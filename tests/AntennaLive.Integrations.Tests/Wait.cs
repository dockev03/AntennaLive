using Xunit;

namespace AntennaLive.Integrations.Tests;

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 500; i++)
        {
            if (condition())
                return;
            await Task.Delay(10);
        }
        Assert.Fail("Condition non atteinte en 5 s.");
    }
}
