using System.Windows;
using System.Windows.Controls;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;
using Session = AntennaLive.App.Tests.RundownFileWindowChecks.Session;

namespace AntennaLive.App.Tests;

/// <summary>
/// Remplacement rapide (CON-25) et ajustement à l'heure fixe (CON-23) dans la vraie fenêtre. Appelé par
/// <see cref="RundownWindowTests"/> : WPF n'accepte qu'une application par processus.
/// </summary>
internal static class RundownFitWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await VerifyReplaceAsync(hide);
        await VerifyFitRemovesAsync(hide);
        await VerifyFitAddsAsync(hide);
    }

    private static string[] Titles(Session session) => [.. session.Rows.Select(row => row.Display.Title)];

    private static void Select(Session session, RundownRow row) => session.Find<DataGrid>("RundownList").SelectedItem = row;

    private static async Task<long> CategoryAsync(Session session, string name) =>
        await new CategoryRepository(session.Studio.Database).AddAsync(name, null, "#AABBCC", default);

    private static async Task<MediaItem> SaveAsync(Session session, string title, double seconds, long? category, string artist)
    {
        await session.Media.SaveBatchAsync([session.Studio.Media(title, seconds) with { CategoryId = category, Artist = artist }], default);
        return (await session.Media.ListAsync(default)).Single(track => track.Title == title);
    }

    private static void Insert(Session session, MediaItem media) =>
        session.Window.InsertRundownTrack(new MediaRow(media, new CategoryChoice(null, "", "")), int.MaxValue);

    private static async Task VerifyReplaceAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        long pop = await CategoryAsync(session, "Pop");
        var a = await SaveAsync(session, "A", 3, pop, "X");
        await SaveAsync(session, "B", 3.2, pop, "Y");
        await SaveAsync(session, "C", 6, pop, "Z");
        await SaveAsync(session, "Hors catégorie", 3, null, "W");
        Insert(session, a);
        var original = session.Rows.Single();
        original.Transition = RundownTransition.Fade;
        Select(session, original);
        session.Click("RundownCutCandidate");
        Assert.True(session.Find<Button>("RundownReplace").IsEnabled);

        // Catégorie du titre, durée la plus proche d'abord, le titre remplacé exclu.
        session.Window.AskReplacement = async model =>
        {
            Assert.Equal("Pop", model.Category?.Name);
            await model.LoadAsync();
            Assert.Equal(["B", "C"], model.Proposals.Select(p => p.Title));
            Assert.Equal("+0:00", model.Proposals[0].DifferenceText);
            return model.Proposals[0];
        };
        await session.Window.ReplaceRundownRowAsync(original);
        var replaced = session.Rows.Single();
        Assert.Equal("B", replaced.Display.Title);
        Assert.Equal(RundownTransition.Fade, replaced.Transition);
        Assert.Equal(RundownPriority.CutCandidate, replaced.Priority);
        Assert.NotEqual(original.Id, replaced.Id);

        // Un seul Ctrl+Z rend la ligne d'origine.
        session.Click("RundownUndo");
        Assert.Same(original, session.Rows.Single());

        // Une ligne « à choisir » : pas de catégorie connue, l'animateur la choisit ; A, déjà au conducteur, passe en dernier.
        session.Window.AskRundownItem = (_, _) => ("Titre [Pop] (3:30), à choisir", TimeSpan.Zero);
        Select(session, original);
        session.Click("RundownAddNote");
        var note = session.Rows.Single(row => row.Kind == RundownItemKind.Note);
        Select(session, note);
        Assert.True(session.Find<Button>("RundownReplace").IsEnabled);
        session.Window.AskReplacement = async model =>
        {
            Assert.Null(model.Category);
            Assert.Empty(model.Proposals);
            model.Category = model.Categories.Single(c => c.Name == "Pop");
            await model.LoadAsync();
            Assert.Equal(["B", "C", "A"], model.Proposals.Select(p => p.Title));
            Assert.Equal(FitText.BreaksRest, model.Proposals[^1].Rule);
            return model.Proposals[0];
        };
        await session.Window.ReplaceRundownRowAsync(note);
        Assert.Equal(["A", "B"], Titles(session));
        Assert.All(session.Rows, row => Assert.Equal(RundownItemKind.Track, row.Kind));

        // Une ligne verrouillée ne se remplace pas.
        var locked = session.Rows[1];
        Select(session, locked);
        session.Click("RundownRequired");
        Assert.False(session.Find<Button>("RundownReplace").IsEnabled);
        session.Window.AskReplacement = _ => throw new InvalidOperationException("Proposition inattendue.");
        await session.Window.ReplaceRundownRowAsync(locked);
    }

    private static async Task VerifyFitRemovesAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        session.Window.AskFit = _ => throw new InvalidOperationException("Proposition inattendue.");
        await session.AddTrackAsync("T1", 100);
        await session.Window.FitRundownToTimeAsync();
        Assert.Equal(FitText.NoFixed, session.Find<TextBlock>("Error").Text);

        await session.AddTrackAsync("T2", 60);
        await session.AddTrackAsync("T3", 20);
        await session.AddTrackAsync("Flash", 5);
        // 180 s de contenu (moins les fondus) avant l'heure : environ 75 s de trop, que seul T2 ramène dans la tolérance.
        Fix(session, session.Rows[3], 100);

        IReadOnlyList<FitOption>? proposed = null;
        session.Window.AskFit = model =>
        {
            Assert.Equal(RundownFitKind.Remove, model.Plan.Kind);
            proposed = model.Options;
            Assert.StartsWith(FitText.FitResult[..10], model.Result);
            return Task.FromResult<IReadOnlyList<FitOption>?>(model.Checked);
        };
        await session.Window.FitRundownToTimeAsync();
        Assert.Equal(["T2"], proposed!.Select(option => option.Title));
        Assert.Equal(["T1", "T3", "Flash"], Titles(session));

        session.Click("RundownUndo");
        Assert.Equal(["T1", "T2", "T3", "Flash"], Titles(session));

        // Rien de coché : rien ne change.
        session.Window.AskFit = model =>
        {
            foreach (var option in model.Options)
                option.IsChecked = false;
            return Task.FromResult<IReadOnlyList<FitOption>?>(model.Checked);
        };
        await session.Window.FitRundownToTimeAsync();
        Assert.Equal(["T1", "T2", "T3", "Flash"], Titles(session));
    }

    private static async Task VerifyFitAddsAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        long gap = await CategoryAsync(session, "Comblement");
        var first = await SaveAsync(session, "T1", 2, gap, "X");
        await SaveAsync(session, "Comble", 45, gap, "Y");
        Insert(session, first);
        await session.AddTrackAsync("Flash", 5);
        Fix(session, session.Rows[1], 45); // 2 s de contenu avant l'heure : il en manque environ 45

        session.Window.AskFit = async model =>
        {
            Assert.Equal(RundownFitKind.Add, model.Plan.Kind);
            Assert.Equal("Comblement", model.Category?.Name); // catégorie du dernier titre avant l'heure fixe
            await model.LoadAsync();
            Assert.Equal(["Comble"], model.Options.Select(option => option.Title)); // T1 est déjà au conducteur
            return model.Checked;
        };
        await session.Window.FitRundownToTimeAsync();
        Assert.Equal(["T1", "Comble", "Flash"], Titles(session));

        session.Click("RundownUndo");
        Assert.Equal(["T1", "Flash"], Titles(session));
    }

    /// <summary>Cale une ligne à une seconde entière située au moins <paramref name="seconds"/> plus loin.</summary>
    private static void Fix(Session session, RundownRow row, double seconds)
    {
        var wanted = DateTimeOffset.Now.AddSeconds(seconds + 1);
        var at = new DateTimeOffset(wanted.Year, wanted.Month, wanted.Day, wanted.Hour, wanted.Minute, wanted.Second, wanted.Offset);
        Select(session, row);
        session.Window.AskFixedTime = _ => new(new FixedTime(TimeOnly.FromDateTime(at.DateTime), FixedTimeMode.Hard));
        session.Click("RundownFixed");
    }
}
