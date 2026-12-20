using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes du remplacement rapide (CON-25) et de l'ajustement à l'heure fixe (CON-23).</summary>
public static class FitText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.FitText", typeof(FitText).Assembly);

    public static string Replace => Resources.GetString(nameof(Replace))!;
    public static string ReplaceTitle => Resources.GetString(nameof(ReplaceTitle))!;
    public static string Category => Resources.GetString(nameof(Category))!;
    public static string Loading => Resources.GetString(nameof(Loading))!;
    public static string NoSuggestion => Resources.GetString(nameof(NoSuggestion))!;
    public static string Unavailable => Resources.GetString(nameof(Unavailable))!;
    public static string ColumnTitle => Resources.GetString(nameof(ColumnTitle))!;
    public static string ColumnArtist => Resources.GetString(nameof(ColumnArtist))!;
    public static string ColumnDuration => Resources.GetString(nameof(ColumnDuration))!;
    public static string ColumnDifference => Resources.GetString(nameof(ColumnDifference))!;
    public static string ColumnRule => Resources.GetString(nameof(ColumnRule))!;
    public static string BreaksArtist => Resources.GetString(nameof(BreaksArtist))!;
    public static string BreaksRest => Resources.GetString(nameof(BreaksRest))!;
    public static string Pfl => Resources.GetString(nameof(Pfl))!;
    public static string PflStop => Resources.GetString(nameof(PflStop))!;
    public static string ApplyReplace => Resources.GetString(nameof(ApplyReplace))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string Replaced => Resources.GetString(nameof(Replaced))!;
    public static string Changed => Resources.GetString(nameof(Changed))!;
    public static string Fit => Resources.GetString(nameof(Fit))!;
    public static string FitTitle => Resources.GetString(nameof(FitTitle))!;
    public static string NoFixed => Resources.GetString(nameof(NoFixed))!;
    public static string FitOk => Resources.GetString(nameof(FitOk))!;
    public static string FitUnreachable => Resources.GetString(nameof(FitUnreachable))!;
    public static string FitOverflow => Resources.GetString(nameof(FitOverflow))!;
    public static string FitMissing => Resources.GetString(nameof(FitMissing))!;
    public static string FitResult => Resources.GetString(nameof(FitResult))!;
    public static string FitApply => Resources.GetString(nameof(FitApply))!;
    public static string FitRemoved => Resources.GetString(nameof(FitRemoved))!;
    public static string FitAdded => Resources.GetString(nameof(FitAdded))!;
    public static string CutMark => Resources.GetString(nameof(CutMark))!;
}
