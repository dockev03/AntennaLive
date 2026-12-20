using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes des modèles d'émission (CON-21).</summary>
public static class ClockText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.ClockText", typeof(ClockText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Open => Resources.GetString(nameof(Open))!;
    public static string Name => Resources.GetString(nameof(Name))!;
    public static string Target => Resources.GetString(nameof(Target))!;
    public static string Slots => Resources.GetString(nameof(Slots))!;
    public static string New => Resources.GetString(nameof(New))!;
    public static string Delete => Resources.GetString(nameof(Delete))!;
    public static string Save => Resources.GetString(nameof(Save))!;
    public static string Generate => Resources.GetString(nameof(Generate))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string Add => Resources.GetString(nameof(Add))!;
    public static string Edit => Resources.GetString(nameof(Edit))!;
    public static string Remove => Resources.GetString(nameof(Remove))!;
    public static string Up => Resources.GetString(nameof(Up))!;
    public static string Down => Resources.GetString(nameof(Down))!;
    public static string SlotTitle => Resources.GetString(nameof(SlotTitle))!;
    public static string SlotKind => Resources.GetString(nameof(SlotKind))!;
    public static string SlotLabel => Resources.GetString(nameof(SlotLabel))!;
    public static string SlotDuration => Resources.GetString(nameof(SlotDuration))!;
    public static string SlotCategory => Resources.GetString(nameof(SlotCategory))!;
    public static string NoCategory => Resources.GetString(nameof(NoCategory))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string KindJingle => Resources.GetString(nameof(KindJingle))!;
    public static string KindTrack => Resources.GetString(nameof(KindTrack))!;
    public static string KindAdvert => Resources.GetString(nameof(KindAdvert))!;
    public static string KindChronicle => Resources.GetString(nameof(KindChronicle))!;
    public static string KindStop => Resources.GetString(nameof(KindStop))!;
    public static string KindNote => Resources.GetString(nameof(KindNote))!;
    public static string Placeholder => Resources.GetString(nameof(Placeholder))!;
    public static string PlaceholderTimed => Resources.GetString(nameof(PlaceholderTimed))!;
    public static string WithCategory => Resources.GetString(nameof(WithCategory))!;
    public static string GeneratedName => Resources.GetString(nameof(GeneratedName))!;
    public static string NewName => Resources.GetString(nameof(NewName))!;
    public static string HourMusic => Resources.GetString(nameof(HourMusic))!;
    public static string HourTalk => Resources.GetString(nameof(HourTalk))!;
    public static string SeedJingle => Resources.GetString(nameof(SeedJingle))!;
    public static string SeedTrack => Resources.GetString(nameof(SeedTrack))!;
    public static string SeedAdvert => Resources.GetString(nameof(SeedAdvert))!;
    public static string SeedChronicle => Resources.GetString(nameof(SeedChronicle))!;
    public static string SeedNews => Resources.GetString(nameof(SeedNews))!;
    public static string SeedGuest => Resources.GetString(nameof(SeedGuest))!;
    public static string Summary => Resources.GetString(nameof(Summary))!;
    public static string GapFree => Resources.GetString(nameof(GapFree))!;
    public static string GapOver => Resources.GetString(nameof(GapOver))!;
    public static string GapExact => Resources.GetString(nameof(GapExact))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string Deleted => Resources.GetString(nameof(Deleted))!;
    public static string Generated => Resources.GetString(nameof(Generated))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string NameTaken => Resources.GetString(nameof(NameTaken))!;
    public static string Gone => Resources.GetString(nameof(Gone))!;
    public static string Failed => Resources.GetString(nameof(Failed))!;
    public static string ConfirmDelete => Resources.GetString(nameof(ConfirmDelete))!;
    public static string DurationInvalid => Resources.GetString(nameof(DurationInvalid))!;
    public static string LabelMissing => Resources.GetString(nameof(LabelMissing))!;
    public static string Empty => Resources.GetString(nameof(Empty))!;
    public static string Fill => Resources.GetString(nameof(Fill))!;
    public static string Rules => Resources.GetString(nameof(Rules))!;
    public static string RulesHint => Resources.GetString(nameof(RulesHint))!;
    public static string TitleRest => Resources.GetString(nameof(TitleRest))!;
    public static string ArtistSeparation => Resources.GetString(nameof(ArtistSeparation))!;
    public static string RulesSaved => Resources.GetString(nameof(RulesSaved))!;
    public static string RulesInvalid => Resources.GetString(nameof(RulesInvalid))!;
    public static string FillReport => Resources.GetString(nameof(FillReport))!;
    public static string FillRelaxed => Resources.GetString(nameof(FillRelaxed))!;
}
