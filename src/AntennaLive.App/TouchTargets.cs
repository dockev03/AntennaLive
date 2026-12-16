namespace AntennaLive.App;

/// <summary>Tailles tactiles (PER-02), en pixels indépendants de l'écran. 48 DIP font environ 11 à 13 mm sur le 34" et le 24".</summary>
public static class TouchTargets
{
    /// <summary>Taille minimale de tout contrôle sur lequel on appuie.</summary>
    public const double Minimum = 48;

    /// <summary>Taille des actions d'antenne (Lecture, Stop, cases du cart wall).</summary>
    public const double OnAir = 56;

    /// <summary>Espace minimal entre deux cibles voisines.</summary>
    public const double Spacing = 8;
}
