namespace AntennaLive.Core;

/// <summary>Type d'une ligne du conducteur (CON-13). Les valeurs sont enregistrées en base : ne pas les renuméroter.</summary>
public enum RundownItemKind
{
    Track = 0,
    /// <summary>Arrêt de la séquence : l'animateur relance.</summary>
    Stop = 1,
    /// <summary>Prise de parole prévue, avec sa durée.</summary>
    Microphone = 2,
    /// <summary>Texte à lire ou à savoir à l'antenne, sans effet sur la lecture.</summary>
    Note = 3,
    /// <summary>Consigne de préparation, masquable en direct, sans effet sur la lecture.</summary>
    Comment = 4
}
