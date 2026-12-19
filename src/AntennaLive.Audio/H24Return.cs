using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>
/// Où le moteur rend le retour H24 (AZC-12, ADR-48). <see cref="Pair"/> : voie gauche de la paire X-USB de la tranche
/// d'écoute studio, 0 pour aucune. <see cref="Pfl"/> : sur la pré-écoute (paire PFL ou casque du mixage interne).
/// </summary>
public sealed record H24Route(H24Stream Stream, int Pair, bool Pfl);

/// <summary>
/// Retour H24 côté moteur. Jamais dans le programme : ni dans le mixage interne, ni sur la paire d'un lecteur. Le service
/// publie une route immuable ; le rendu la lit une fois par bloc, sans verrou ni allocation.
/// </summary>
public sealed class H24Return
{
    private readonly float[] scratch = new float[4096 * 2];
    private H24Route? route;

    public H24Route? Route
    {
        get => Volatile.Read(ref route);
        set => Volatile.Write(ref route, value);
    }

    /// <summary>Vrai si cette paire ne sert à aucun lecteur, pré-écoute comprise : le retour peut y aller.</summary>
    public static bool IsFreePair(RoutingMatrix routes, int pair)
    {
        if (pair < 1 || pair >= RoutingMatrix.ChannelCount || pair % 2 == 0)
            return false;
        for (int i = 0; i < RoutingMatrix.PlayerCount; i++)
            if (routes[(PlayerId)i] == pair)
                return false;
        return true;
    }

    /// <summary>Sortie X-USB : ajoute le retour à sa paire et, si demandé, à la paire de pré-écoute.</summary>
    internal void RenderConsole(Span<float> output, int stride, int frames, RoutingMatrix routes, bool previewIdle)
    {
        if (Route is not { } current)
            return;
        int pair = current.Pair > 0 && IsFreePair(routes, current.Pair) ? current.Pair : 0;
        bool pfl = current.Pfl && previewIdle;
        if (pair == 0 && !pfl)
            return;

        var stereo = scratch.AsSpan(0, frames * 2);
        int samples = current.Stream.Render(stereo);
        if (pair > 0)
            Add(output, stride, pair - 1, stereo[..samples]);
        if (pfl)
            Add(output, stride, routes[PlayerId.Preview] - 1, stereo[..samples]);
    }

    /// <summary>Casque du mixage interne : seul consommateur du retour dans ce mode.</summary>
    internal void RenderHeadphones(Span<float> stereo, bool previewIdle)
    {
        if (Route is not { Pfl: true } current || !previewIdle)
            return;
        var block = scratch.AsSpan(0, Math.Min(stereo.Length, scratch.Length));
        while (stereo.Length > 0)
        {
            int count = Math.Min(stereo.Length, block.Length);
            int samples = current.Stream.Render(block[..count]);
            for (int i = 0; i < samples; i++)
                stereo[i] += block[i];
            if (samples < count)
                return;
            stereo = stereo[count..];
        }
    }

    private static void Add(Span<float> output, int stride, int offset, ReadOnlySpan<float> stereo)
    {
        for (int sample = 0; sample < stereo.Length; sample += 2, offset += stride)
        {
            output[offset] += stereo[sample];
            output[offset + 1] += stereo[sample + 1];
        }
    }

    /// <summary>Pré-écoute du casque en mixage interne : lecteur de pré-écoute, puis retour H24 s'il est inactif.</summary>
    internal sealed class HeadphoneSource(Player preview, H24Return h24) : IWaveProvider
    {
        public WaveFormat WaveFormat => preview.WaveFormat;

        public int Read(Span<byte> buffer)
        {
            int read = preview.Read(buffer);
            var stereo = MemoryMarshal.Cast<byte, float>(buffer[..(read - read % WaveFormat.BlockAlign)]);
            h24.RenderHeadphones(stereo, IsIdle(preview.RenderState));
            return read;
        }
    }

    /// <summary>Aucun extrait chargé sur la pré-écoute : un PFL de titre coupe le retour.</summary>
    public static bool IsIdle(PlayerState state) => state is PlayerState.Empty or PlayerState.Played;
}
