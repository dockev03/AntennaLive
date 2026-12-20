using System.Resources;

namespace AntennaLive.App;

public static class AccessText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.AccessText", typeof(AccessText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string WhoAreYou => Resources.GetString(nameof(WhoAreYou))!;
    public static string AdminEntry => Resources.GetString(nameof(AdminEntry))!;
    public static string AdminTitle => Resources.GetString(nameof(AdminTitle))!;
    public static string AdminPrompt => Resources.GetString(nameof(AdminPrompt))!;
    public static string CodePrompt => Resources.GetString(nameof(CodePrompt))!;
    public static string NoCodeEntry => Resources.GetString(nameof(NoCodeEntry))!;
    public static string Ok => Resources.GetString(nameof(Ok))!;
    public static string Erase => Resources.GetString(nameof(Erase))!;
    public static string Quit => Resources.GetString(nameof(Quit))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string Wrong => Resources.GetString(nameof(Wrong))!;
    public static string Locked => Resources.GetString(nameof(Locked))!;
    public static string Required => Resources.GetString(nameof(Required))!;
    public static string CodesButton => Resources.GetString(nameof(CodesButton))!;
    public static string CodesTitle => Resources.GetString(nameof(CodesTitle))!;
    public static string CodesHelp => Resources.GetString(nameof(CodesHelp))!;
    public static string AdminCode => Resources.GetString(nameof(AdminCode))!;
    public static string ProfileCode => Resources.GetString(nameof(ProfileCode))!;
    public static string NewCode => Resources.GetString(nameof(NewCode))!;
    public static string ConfirmCode => Resources.GetString(nameof(ConfirmCode))!;
    public static string SetCode => Resources.GetString(nameof(SetCode))!;
    public static string RemoveCode => Resources.GetString(nameof(RemoveCode))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string Protected => Resources.GetString(nameof(Protected))!;
    public static string Open => Resources.GetString(nameof(Open))!;
    public static string Mismatch => Resources.GetString(nameof(Mismatch))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string Removed => Resources.GetString(nameof(Removed))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string SessionMenu => Resources.GetString(nameof(SessionMenu))!;
    public static string LeaveAdmin => Resources.GetString(nameof(LeaveAdmin))!;
    public static string EnterAdmin => Resources.GetString(nameof(EnterAdmin))!;
    public static string SessionPresenter => Resources.GetString(nameof(SessionPresenter))!;
    public static string SessionAdmin => Resources.GetString(nameof(SessionAdmin))!;
    public static string AdminFellBack => Resources.GetString(nameof(AdminFellBack))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
    public static string ResetDone => Resources.GetString(nameof(ResetDone))!;
}
