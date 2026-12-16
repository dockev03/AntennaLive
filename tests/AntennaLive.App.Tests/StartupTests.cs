using System.Security.Cryptography;
using AntennaLive.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class StartupTests
{
    [Fact]
    public void SecretsRoundTripAndRejectCorruption()
    {
        var protector = new SecretProtector();
        var original = RandomNumberGenerator.GetBytes(32);
        var encrypted = protector.Protect(original);
        Assert.NotEqual(original, encrypted);
        Assert.Equal(original, protector.Unprotect(encrypted));
        encrypted[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => protector.Unprotect(encrypted));
    }

    [Fact]
    public async Task HostWritesDiagnosticWithoutExposingSecrets()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var marker = Guid.NewGuid().ToString();
            using (var host = App.BuildHost(directory.FullName, Path.Combine(directory.FullName, "studio.db")))
            {
                await host.Services.GetRequiredService<StudioDatabase>().InitializeAsync(default);
                await host.StartAsync();
                host.Services.GetRequiredService<SecretProtector>().Protect(System.Text.Encoding.UTF8.GetBytes(marker));
                host.Services.GetRequiredService<ILogger<StartupTests>>().LogInformation("StudioCheck");
                await host.StopAsync();
            }
            var logs = string.Join("", directory.GetFiles("studio-*.log").Select(file => File.ReadAllText(file.FullName)));
            Assert.Contains("StudioCheck", logs);
            Assert.DoesNotContain(marker, logs);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
