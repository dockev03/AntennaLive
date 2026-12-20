using System.Text;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Annuler / rétablir et papier de secours dans la vraie fenêtre (CON-24, CON-27). Appelé par
/// <see cref="RundownWindowTests"/> : WPF n'accepte qu'une application par processus.
/// </summary>
internal static class RundownUndoPrintWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await VerifyUndoAsync(hide);
        await VerifyPrintAsync(hide);
    }

    private static string[] Titles(RundownFileWindowChecks.Session session) => [.. session.Rows.Select(row => row.Title)];

    private static async Task VerifyUndoAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await RundownFileWindowChecks.Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        var undo = session.Find<Button>("RundownUndo");
        var redo = session.Find<Button>("RundownRedo");
        Assert.False(undo.IsEnabled);
        Assert.False(redo.IsEnabled);

        await session.AddTrackAsync("A", 3);
        await session.AddTrackAsync("B", 3);
        await session.AddTrackAsync("C", 3);
        Assert.True(undo.IsEnabled);
        Assert.False(redo.IsEnabled);

        session.Click("RundownUndo");
        Assert.Equal(["A", "B"], Titles(session));
        Assert.True(redo.IsEnabled);
        session.Click("RundownRedo");
        Assert.Equal(["A", "B", "C"], Titles(session));
        Assert.False(redo.IsEnabled);

        // Suppression, puis retour de la même ligne à sa place.
        var rows = session.Rows;
        session.Find<DataGrid>("RundownList").SelectedItem = rows[1];
        session.Click("RundownRemove");
        Assert.Equal(["A", "C"], Titles(session));
        session.Click("RundownUndo");
        Assert.Equal(["A", "B", "C"], Titles(session));
        Assert.Same(rows[1], session.Rows[1]);

        // Déplacement.
        session.Window.MoveRundownRow(rows[2], 0);
        Assert.Equal(["C", "A", "B"], Titles(session));
        session.Click("RundownUndo");
        Assert.Equal(["A", "B", "C"], Titles(session));

        // Transition réglée dans la grille, priorité et heure fixe.
        rows[1].Transition = RundownTransition.Fade;
        session.Click("RundownUndo");
        Assert.Equal(RundownTransition.Auto, rows[1].Transition);
        session.Click("RundownRedo");
        Assert.Equal(RundownTransition.Fade, rows[1].Transition);
        session.Find<DataGrid>("RundownList").SelectedItem = rows[0];
        session.Click("RundownCutCandidate");
        Assert.Equal(RundownPriority.CutCandidate, rows[0].Priority);
        session.Click("RundownUndo");
        Assert.Equal(RundownPriority.Normal, rows[0].Priority);

        // Ligne spéciale ajoutée puis modifiée : deux annulations, deux retours.
        session.Window.AskRundownItem = (kind, row) => (row is null ? "Première" : "Seconde", TimeSpan.Zero);
        session.Click("RundownAddNote");
        var note = session.Rows.Single(row => row.Kind == RundownItemKind.Note);
        session.Find<DataGrid>("RundownList").SelectedItem = note;
        session.Click("RundownEdit");
        Assert.Equal("Seconde", session.Rows.Single(row => row.Kind == RundownItemKind.Note).Title);
        session.Click("RundownUndo");
        Assert.Same(note, session.Rows.Single(row => row.Kind == RundownItemKind.Note));
        Assert.Equal("Première", note.Title);
        session.Click("RundownUndo");
        Assert.Equal(["A", "B", "C"], Titles(session));

        // Une modification neuve efface le « rétablir ».
        Assert.True(redo.IsEnabled);
        session.Window.MoveRundownRow(rows[2], 0);
        Assert.False(redo.IsEnabled);

        // Verrouillage puis ajout : annuler l'ajout garde le verrou, rétablir ramène la ligne.
        session.Find<DataGrid>("RundownList").SelectedItem = rows[0];
        session.Click("RundownRequired");
        Assert.Equal(RundownPriority.Required, rows[0].Priority);
        await session.AddTrackAsync("D", 3);
        Assert.Equal(["C", "A", "B", "D"], Titles(session));
        session.Click("RundownUndo");
        Assert.Equal(["C", "A", "B"], Titles(session));
        Assert.Equal(RundownPriority.Required, rows[0].Priority);
        session.Click("RundownRedo");
        Assert.Equal(["C", "A", "B", "D"], Titles(session));

        // Tout défaire ramène le conducteur vide et grise le bouton.
        while (undo.IsEnabled)
            session.Click("RundownUndo");
        Assert.Empty(session.Rows);
        Assert.False(undo.IsEnabled);
    }

    private static async Task VerifyPrintAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await RundownFileWindowChecks.Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        await session.AddTrackAsync("Désenchantée (version)", 90);
        session.Window.AskRundownItem = (_, _) => ("Chronique du jour", TimeSpan.FromSeconds(30));
        session.Click("RundownAddMicrophone");
        var rows = session.Rows;
        rows[0].Priority = RundownPriority.Required;

        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "secours.pdf");
            session.Window.AskPdfPath = _ => path;
            session.Click("RundownExportPdf");
            await FaderStudio.UntilAsync(() => File.Exists(path) && new FileInfo(path).Length > 0, "PDF écrit");
            string pdf = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(path));
            Assert.StartsWith("%PDF-1.4", pdf);
            Assert.Contains("Chronique du jour", pdf);
            Assert.Contains("D\\351senchant\\351e", pdf);
            Assert.StartsWith("PDF enregistré", session.Find<TextBlock>("Error").Text);

            IReadOnlyList<IReadOnlyList<string>>? sent = null;
            session.Window.PrintRundownPages = (pages, _) =>
            {
                sent = pages;
                return true;
            };
            session.Click("RundownPrint");
            var page = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyList<string>>>(sent));
            Assert.Contains(page, line => line.Contains("Désenchantée") && line.Contains("verrouillé", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(page, line => line.Contains("MICRO Chronique du jour"));

            // Refus de l'enregistrement : rien n'est écrit.
            session.Window.AskPdfPath = _ => null;
            File.Delete(path);
            session.Click("RundownExportPdf");
            await Task.Delay(100);
            Assert.False(File.Exists(path));
        }
        finally { folder.Delete(true); }
    }
}
