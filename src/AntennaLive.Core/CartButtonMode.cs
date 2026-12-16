namespace AntennaLive.Core;

/// <summary>Comportement d'une case du cart wall à l'appui (CW-04). La valeur numérique est stockée en base.</summary>
public enum CartButtonMode
{
    /// <summary>Joue une fois ; un appui pendant la lecture est ignoré.</summary>
    OneShot = 0,
    /// <summary>Joue en boucle ; un appui pendant la lecture l'arrête avec fondu.</summary>
    Loop = 1,
    /// <summary>Joue une fois ; un appui pendant la lecture l'arrête avec fondu.</summary>
    Toggle = 2,
    /// <summary>Un appui pendant la lecture repart du début.</summary>
    Restart = 3
}
