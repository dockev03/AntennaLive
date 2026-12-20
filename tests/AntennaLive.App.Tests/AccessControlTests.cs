using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class AccessControlTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData(AccessRole.Admin, Permission.ChangeConfiguration, true)]
    [InlineData(AccessRole.Admin, Permission.DeleteMedia, true)]
    [InlineData(AccessRole.Admin, Permission.ManageProfiles, true)]
    [InlineData(AccessRole.Presenter, Permission.ChangeConfiguration, false)]
    [InlineData(AccessRole.Presenter, Permission.DeleteMedia, false)]
    [InlineData(AccessRole.Presenter, Permission.ManageProfiles, false)]
    public void RolesHaveTheExpectedRights(AccessRole role, Permission permission, bool allowed) =>
        Assert.Equal(allowed, AccessPolicy.Allows(role, permission));

    [Theory]
    [InlineData("123456", true)]
    [InlineData("000000", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12345a", false)]
    [InlineData("١٢٣٤٥٦", false)]
    [InlineData(" 12345", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ACodeIsSixAsciiDigits(string? code, bool valid) => Assert.Equal(valid, AccessCode.IsValid(code));

    [Fact]
    public void AHashVerifiesOnlyItsOwnCodeAndIsSalted()
    {
        string first = AccessCode.Hash("123456");
        string second = AccessCode.Hash("123456");
        Assert.NotEqual(first, second);
        Assert.DoesNotContain("123456", first);
        Assert.True(AccessCode.Verify("123456", first));
        Assert.True(AccessCode.Verify("123456", second));
        Assert.False(AccessCode.Verify("123457", first));
        Assert.Throws<ArgumentException>(() => AccessCode.Hash("12"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1.1.x.y")]
    [InlineData("v2.120000.AAAA.AAAA")]
    [InlineData("v1.abc.AAAA.AAAA")]
    [InlineData("v1.120000.!!.AAAA")]
    [InlineData("v1.120000..")]
    public void AnUnreadableStoredValueNeverVerifies(string? stored) => Assert.False(AccessCode.Verify("123456", stored));

    [Fact]
    public void ABadlyFormedCodeNeverVerifies() => Assert.False(AccessCode.Verify("12", AccessCode.Hash("123456")));

    [Fact]
    public void ThreeFailuresAreFreeThenTheDelayDoublesUpToTheCap()
    {
        var time = new ManualTime();
        var lockout = new AccessLockout(time);
        for (int i = 0; i < AccessLockout.FreeAttempts; i++)
        {
            lockout.RegisterFailure();
            Assert.False(lockout.IsLocked);
        }

        lockout.RegisterFailure();
        Assert.Equal(TimeSpan.FromSeconds(30), lockout.Remaining);
        time.Advance(29);
        Assert.True(lockout.IsLocked);
        time.Advance(1);
        Assert.False(lockout.IsLocked);

        lockout.RegisterFailure();
        Assert.Equal(TimeSpan.FromSeconds(60), lockout.Remaining);
        for (int i = 0; i < 20; i++)
            lockout.RegisterFailure();
        Assert.Equal(AccessLockout.MaxDelay, lockout.Remaining);
    }

    [Fact]
    public void ARightCodeClearsTheFailures()
    {
        var lockout = new AccessLockout(new ManualTime());
        for (int i = 0; i < 6; i++)
            lockout.RegisterFailure();
        Assert.True(lockout.IsLocked);
        lockout.Reset();
        Assert.False(lockout.IsLocked);
        Assert.Equal(0, lockout.Failures);
    }

    [Fact]
    public void AnAdminFallsBackToPresenterAfterTenIdleMinutesAndKeepsTheProfile()
    {
        var time = new ManualTime();
        var session = new AccessSession(time);
        var changes = 0;
        session.Changed += (_, _) => changes++;
        session.StartPresenter(7);
        session.Elevate();
        Assert.True(session.Allows(Permission.ChangeConfiguration));

        time.Advance(9 * 60 + 59);
        Assert.False(session.ExpireIfIdle());
        Assert.Equal(AccessRole.Admin, session.Role);

        time.Advance(1);
        Assert.True(session.ExpireIfIdle());
        Assert.Equal(AccessRole.Presenter, session.Role);
        Assert.Equal(7, session.PresenterId);
        Assert.False(session.Allows(Permission.DeleteMedia));
        Assert.False(session.ExpireIfIdle());
        Assert.Equal(3, changes);
    }

    [Fact]
    public void AnActionRestartsTheIdleDelay()
    {
        var time = new ManualTime();
        var session = new AccessSession(time);
        session.StartAdmin(1);
        time.Advance(9 * 60);
        session.Touch();
        time.Advance(9 * 60);
        Assert.False(session.ExpireIfIdle());
        time.Advance(60);
        Assert.True(session.ExpireIfIdle());
    }

    [Fact]
    public void ChangingProfileKeepsNoStaleRights()
    {
        var session = new AccessSession(new ManualTime());
        session.StartAdmin(1);
        session.StartPresenter(2);
        Assert.False(session.Allows(Permission.ChangeConfiguration));
        Assert.Equal(2, session.PresenterId);
    }

    private async Task<(AccessRepository Access, CartWallRepository Wall)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        return (new AccessRepository(database), new CartWallRepository(database));
    }

    [Fact]
    public async Task AnExistingProfileStartsWithoutCodeAndTheAdminCodeIsAbsent()
    {
        var (access, _) = await OpenAsync();
        var profile = Assert.Single(await access.ListProfilesAsync(default));
        Assert.Equal("Studio", profile.Name);
        Assert.False(profile.HasCode);
        Assert.Null(await access.GetAdminCodeAsync(default));
    }

    [Fact]
    public async Task APresenterCodeIsStoredAsAHashAndRemoved()
    {
        var (access, wall) = await OpenAsync();
        var profile = await wall.AddPresenterAsync("Matin", "Jingles", default);
        string hash = AccessCode.Hash("246810");
        Assert.True(await access.SetPresenterCodeAsync(profile.Id, hash, default));
        Assert.True(AccessCode.Verify("246810", await access.GetPresenterCodeAsync(profile.Id, default)));
        Assert.True((await access.ListProfilesAsync(default)).Single(p => p.Id == profile.Id).HasCode);

        Assert.True(await access.SetPresenterCodeAsync(profile.Id, null, default));
        Assert.Null(await access.GetPresenterCodeAsync(profile.Id, default));
        Assert.False(await access.SetPresenterCodeAsync(9999, hash, default));
    }

    [Fact]
    public async Task TheAdminCodeIsSetReplacedAndCleared()
    {
        var (access, _) = await OpenAsync();
        await access.SetAdminCodeAsync(AccessCode.Hash("111111"), default);
        await access.SetAdminCodeAsync(AccessCode.Hash("222222"), default);
        var stored = await access.GetAdminCodeAsync(default);
        Assert.True(AccessCode.Verify("222222", stored));
        Assert.False(AccessCode.Verify("111111", stored));

        await access.ClearAdminCodeAsync(default);
        Assert.Null(await access.GetAdminCodeAsync(default));
    }

    [Fact]
    public async Task DeletingAProfileDeletesItsCode()
    {
        var (access, wall) = await OpenAsync();
        var profile = await wall.AddPresenterAsync("Soir", "Jingles", default);
        await access.SetPresenterCodeAsync(profile.Id, AccessCode.Hash("135790"), default);
        Assert.True(await wall.DeletePresenterAsync(profile.Id, default));
        Assert.DoesNotContain(await access.ListProfilesAsync(default), p => p.Id == profile.Id);
        Assert.Null(await access.GetPresenterCodeAsync(profile.Id, default));
    }

    private async Task<(AccessAuthenticator Auth, AccessRepository Access, CartWallRepository Wall, ManualTime Time)> OpenAuthAsync()
    {
        var (access, wall) = await OpenAsync();
        var time = new ManualTime();
        var auth = new AccessAuthenticator(access, time);
        await auth.LoadAsync(default);
        return (auth, access, wall, time);
    }

    [Fact]
    public async Task WithoutAnAdminCodeEveryoneIsLetIn()
    {
        var (auth, _, _, _) = await OpenAuthAsync();
        Assert.False(auth.AdminCodeSet);
        Assert.Equal(AccessAttempt.Granted, await auth.VerifyAdminAsync("", default));
    }

    [Fact]
    public async Task TheAdminCodeIsCheckedLockedAfterThreeFailuresAndFreedByTime()
    {
        var (auth, _, _, time) = await OpenAuthAsync();
        await auth.SetAdminCodeAsync("424242", default);
        Assert.True(auth.AdminCodeSet);
        for (int i = 0; i < AccessLockout.FreeAttempts; i++)
            Assert.Equal(AccessAttempt.Wrong, await auth.VerifyAdminAsync("000000", default));

        Assert.Equal(AccessAttempt.Wrong, await auth.VerifyAdminAsync("000000", default));
        Assert.Equal(AccessAttempt.Locked, await auth.VerifyAdminAsync("424242", default));
        time.Advance(30);
        Assert.Equal(AccessAttempt.Granted, await auth.VerifyAdminAsync("424242", default));
        Assert.Equal(0, auth.Failures);
    }

    [Fact]
    public async Task APresenterWithoutCodeOpensWithATapAndOneWithACodeNeedsIt()
    {
        var (auth, access, wall, _) = await OpenAuthAsync();
        var matin = await wall.AddPresenterAsync("Matin", "Jingles", default);
        Assert.Equal(AccessAttempt.Granted, await auth.VerifyPresenterAsync(matin.Id, "", default));

        Assert.True(await auth.SetPresenterCodeAsync(matin.Id, "135791", default));
        Assert.Equal(AccessAttempt.Wrong, await auth.VerifyPresenterAsync(matin.Id, "135790", default));
        Assert.Equal(AccessAttempt.Granted, await auth.VerifyPresenterAsync(matin.Id, "135791", default));
        Assert.DoesNotContain("135791", await access.GetPresenterCodeAsync(matin.Id, default));
    }

    [Fact]
    public async Task TheResetFlagClearsTheAdminCodeAndIsRemoved()
    {
        var (auth, access, _, _) = await OpenAuthAsync();
        await auth.SetAdminCodeAsync("424242", default);
        Assert.False(await auth.ApplyResetFlagAsync(directory.FullName, default));
        Assert.True(auth.AdminCodeSet);

        var flag = Path.Combine(directory.FullName, AccessAuthenticator.ResetFlagName);
        await File.WriteAllTextAsync(flag, "");
        Assert.True(await auth.ApplyResetFlagAsync(directory.FullName, default));
        Assert.False(File.Exists(flag));
        Assert.False(auth.AdminCodeSet);
        Assert.Null(await access.GetAdminCodeAsync(default));
        Assert.Equal(AccessAttempt.Granted, await auth.VerifyAdminAsync("", default));
    }

    public void Dispose() => directory.Delete(true);
}
