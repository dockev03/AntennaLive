namespace AntennaLive.Core;

/// <summary>Voie de lecture d'une case du cart wall (CW-07). La valeur numérique est stockée en base.</summary>
public enum CartLane
{
    A = 0,
    B = 1,
    C = 2,
    D = 3
}

/// <summary>Groupes exclusifs du cart wall (CW-12) : 0 = aucun groupe, puis 1 à <see cref="Max"/>.</summary>
public static class CartExclusiveGroup
{
    public const int None = 0;
    public const int Max = 8;

    public static bool IsValid(int group) => group is >= None and <= Max;
}
