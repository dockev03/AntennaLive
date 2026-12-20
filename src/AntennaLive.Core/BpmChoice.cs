namespace AntennaLive.Core;

public enum BpmSource { None, Manual, Tag, Detected }

/// <summary>Tempo affiché d'un titre (MED-20) : la valeur saisie ou détectée à la demande, puis le tag, puis la détection.</summary>
public readonly record struct BpmChoice(long? Value, BpmSource Source)
{
    public static BpmChoice Resolve(long? manual, long? tag, long? detected) =>
        manual is > 0 ? new(manual, BpmSource.Manual)
        : tag is > 0 ? new(tag, BpmSource.Tag)
        : detected is > 0 ? new(detected, BpmSource.Detected)
        : new(null, BpmSource.None);
}
