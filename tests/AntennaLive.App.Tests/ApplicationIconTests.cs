using System.Xml.Linq;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Icône de l'application (PER-13) : toutes les tailles présentes, déclarée par les deux exécutables.</summary>
public sealed class ApplicationIconTests
{
    private static readonly string Sources = Path.Combine(FindRoot(), "src");

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AntennaLive.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("AntennaLive.sln");
    }

    [Fact]
    public void IconHoldsEverySizeFrom16To256()
    {
        using var reader = new BinaryReader(File.OpenRead(Path.Combine(Sources, "AntennaLive.App", "Assets", "AntennaLive.ico")));
        Assert.Equal(0, reader.ReadUInt16());
        Assert.Equal(1, reader.ReadUInt16());

        var sizes = new int[reader.ReadUInt16()];
        for (var i = 0; i < sizes.Length; i++)
        {
            var entry = reader.ReadBytes(16);
            sizes[i] = entry[0] == 0 ? 256 : entry[0];
        }

        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 128, 256], sizes);
    }

    [Theory]
    [InlineData("AntennaLive.App")]
    [InlineData("AntennaLive.Supervisor")]
    public void ExecutableDeclaresTheIcon(string project)
    {
        var folder = Path.Combine(Sources, project);
        var declared = XDocument.Load(Path.Combine(folder, project + ".csproj"))
            .Descendants("ApplicationIcon").Single().Value;
        Assert.True(File.Exists(Path.Combine(folder, declared)));
    }
}
