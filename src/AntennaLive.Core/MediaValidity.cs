namespace AntennaLive.Core;

public readonly record struct MediaValidity(DateOnly? From, DateOnly? To)
{
    public bool IsOrdered => From is null || To is null || From <= To;
}
