using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using AntennaLive.Audio;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class DiagnosticsTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData(0u, 0u, false)]
    [InlineData(0u, 1u, true)]
    [InlineData(0u, 2u, null)]
    [InlineData(2u, 0u, null)]
    public void UsbPolicyDistinguishesUnavailableFromDisabled(uint result, uint index, bool? expected) =>
        Assert.Equal(expected, WindowsAudioDiagnostics.DecodeUsb(result, index));

    [Theory]
    [InlineData(0u, "00000000-0000-0000-0000-000000000000", "Balanced")]
    [InlineData(0u, "961cc777-2547-4f9d-8174-7d86181b8a7a", "Efficiency")]
    [InlineData(0u, "ded574b5-45a0-4f42-8737-46345c09c238", "Performance")]
    [InlineData(0u, "00000000-0000-0000-0000-000000000001", null)]
    [InlineData(2u, "00000000-0000-0000-0000-000000000000", null)]
    public void PowerModesReportOnlyDocumentedValues(uint result, string mode, string? expected) =>
        Assert.Equal(expected, WindowsAudioDiagnostics.DecodeMode(result, Guid.Parse(mode))?.ToString());

    [Fact]
    public async Task WindowsProbeReadsTheProcessPriority()
    {
        using var current = Process.GetCurrentProcess();
        Assert.Equal(current.PriorityClass, (await WindowsAudioDiagnostics.ReadAsync(default)).Priority);
    }

    [Fact]
    public async Task ExportIncludesOpenRollingLogAndOnlyAllowedSettings()
    {
        const string prefix = "2026-12-18 12:00:00.000 +01:00 [INF] ";
        var logs = directory.CreateSubdirectory("logs");
        string path = Path.Combine(logs.FullName, "studio-20261218_001.log");
        using var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite));
        await writer.WriteLineAsync(prefix + "AzuraCast : Offline");
        await writer.WriteLineAsync(prefix + "Webhook « SECRET » (mic_open) : HTTP 200");
        await writer.WriteLineAsync("SECRET suite");
        await writer.FlushAsync();
        await File.WriteAllTextAsync(Path.Combine(logs.FullName, "studio.db"), "SECRET");
        await File.WriteAllTextAsync(Path.Combine(logs.FullName, "studio-config.log"), "SECRET");

        string zip = Path.Combine(directory.FullName, "support.zip");
        await new SupportArchive(logs.FullName).ExportAsync(zip, OutputMode.XUsb, false, RoutingMatrix.Default, default);

        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(2, archive.Entries.Count);
        using var log = new StreamReader(archive.GetEntry("logs/studio-20261218_001.log")!.Open());
        Assert.Equal(prefix + "AzuraCast : Offline" + Environment.NewLine, await log.ReadToEndAsync());
        using var settings = JsonDocument.Parse(archive.GetEntry("configuration.json")!.Open());
        Assert.Equal("XUsb", settings.RootElement.GetProperty("OutputMode").GetString());
        Assert.Equal(31, settings.RootElement.GetProperty("Routing").GetProperty("Preview").GetInt32());
        Assert.DoesNotContain("SECRET", settings.RootElement.GetRawText());
    }

    [Fact]
    public async Task ExportFailureAndCancellationPreserveAnExistingDestination()
    {
        string zip = Path.Combine(directory.FullName, "support.zip");
        await File.WriteAllTextAsync(zip, "previous");
        var archive = new SupportArchive(Path.Combine(directory.FullName, "missing"));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            archive.ExportAsync(zip, OutputMode.Offline, false, RoutingMatrix.Default, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            archive.ExportAsync(zip, OutputMode.Offline, false, RoutingMatrix.Default, new CancellationToken(true)));
        Assert.Equal("previous", await File.ReadAllTextAsync(zip));
        Assert.Empty(directory.GetFiles("*.part"));
    }

    public void Dispose() => directory.Delete(true);
}
