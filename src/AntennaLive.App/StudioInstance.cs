namespace AntennaLive.App;

internal static class StudioInstance
{
    internal const string Name = @"Global\AntennaLive.Studio.5a510e36-85ca-467c-963d-e1a5d8506864";

    // The kernel keeps the marker alive until the last handle closes, even after a crash.
    internal static Mutex? TryAcquire(string name = Name)
    {
        try
        {
            var marker = new Mutex(initiallyOwned: false, name, out bool created);
            if (created)
                return marker;
            marker.Dispose();
        }
        catch (UnauthorizedAccessException)
        {
            // Another Windows user can own the global marker without granting access to it.
        }
        return null;
    }
}
