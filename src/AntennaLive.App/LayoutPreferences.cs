using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Disposition des fenêtres (PER-01), réglage local <c>layout.v1</c>. Aucune disposition enregistrée : défauts calculés.</summary>
public sealed class LayoutPreferences(SettingRepository settings)
{
    internal const string Key = "layout.v1";

    private sealed record ModuleDto(string? Module, string? Monitor, double X, double Y, double Width, double Height,
        bool Fullscreen, bool OpenAtStartup);

    private sealed record LayoutDto(int Version, List<ModuleDto>? Modules);

    public StudioLayout? Saved { get; private set; }

    /// <summary>Faux si la valeur enregistrée est illisible ou incohérente : aucune disposition n'est alors retenue.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        Saved = null;
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json is null)
            return true;
        try
        {
            var dto = JsonSerializer.Deserialize<LayoutDto>(json);
            if (dto is not { Version: 1, Modules: { } modules })
                return false;
            var layout = new StudioLayout([.. modules.Select(ToModule)]);
            if (!layout.IsValid)
                return false;
            Saved = layout;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    public async Task SaveAsync(StudioLayout layout, CancellationToken token)
    {
        if (!layout.IsValid)
            throw new ArgumentException("Disposition invalide.", nameof(layout));
        var dto = new LayoutDto(1, [.. layout.Modules.Select(m => new ModuleDto(m.Module.ToString(), m.MonitorId,
            m.Area.X, m.Area.Y, m.Area.Width, m.Area.Height, m.Fullscreen, m.OpenAtStartup))]);
        await settings.SetAsync(Key, JsonSerializer.Serialize(dto), token).ConfigureAwait(false);
        Saved = layout;
    }

    private static ModuleLayout ToModule(ModuleDto dto)
    {
        if (!Enum.TryParse(dto.Module, out StudioModule module) || !Enum.IsDefined(module))
            throw new ArgumentException("Module inconnu.");
        return new ModuleLayout(module, dto.Monitor, new RelativeRect(dto.X, dto.Y, dto.Width, dto.Height),
            dto.Fullscreen, dto.OpenAtStartup);
    }
}
