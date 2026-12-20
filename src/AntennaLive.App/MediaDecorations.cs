using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Ce qu'un coin de lecteur, de cartouche ou de case affiche d'un titre (MED-20, MED-21).</summary>
public sealed record MediaDecor(string Bpm, ImageSource? Cover)
{
    public static readonly MediaDecor None = new("", null);

    public bool IsEmpty => Bpm.Length == 0 && Cover is null;
}

/// <summary>
/// Tempo et pochette des titres affichés à l'antenne (MED-20, MED-21). Lus une fois par titre, hors du thread de
/// l'interface, puis gardés en mémoire ; jamais d'accès au moteur audio. Une panne de base donne un coin vide.
/// </summary>
public sealed class MediaDecorations(MediaRepository media)
{
    public const int ThumbnailSize = 256;
    private const int DisplayWidth = 200;
    private const int MaxEntries = 512;

    private readonly Dictionary<long, Task<MediaDecor>> cache = [];
    private readonly Lock gate = new();

    /// <summary>Instance de l'application ; <c>null</c> dans les tests et le concepteur, où les coins restent vides.</summary>
    public static MediaDecorations? Shared { get; set; }

    public Task<MediaDecor> GetAsync(long id)
    {
        lock (gate)
        {
            if (cache.TryGetValue(id, out var known))
                return known;
            if (cache.Count >= MaxEntries)
                cache.Clear();
            return cache[id] = Task.Run(() => LoadAsync(id));
        }
    }

    /// <summary>Oublie ce titre : sa pochette ou son tempo vient de changer.</summary>
    public void Invalidate(long id)
    {
        lock (gate)
            cache.Remove(id);
    }

    private async Task<MediaDecor> LoadAsync(long id)
    {
        try
        {
            var item = (await media.FindAsync([id], CancellationToken.None).ConfigureAwait(false)).FirstOrDefault();
            if (item is null)
                return MediaDecor.None;

            var bpm = item.BpmValue;
            string text = bpm.Value is null ? "" : bpm.Source == BpmSource.Detected ? $"~{bpm.Value}" : bpm.Value.ToString()!;
            var image = await media.CoverAsync(id, CancellationToken.None).ConfigureAwait(false);
            return new(text, image is null ? null : Decode(image));
        }
        catch (Exception)
        {
            lock (gate)
                cache.Remove(id); // Une panne de base ne fige pas un coin vide : le prochain affichage réessaie.
            return MediaDecor.None;
        }
    }

    private static ImageSource? Decode(byte[] image)
    {
        try
        {
            using var stream = new MemoryStream(image);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = DisplayWidth;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Miniature JPEG de 256 px au plus (MED-21), ou <c>null</c> si l'image n'est pas lisible. Appelée par le worker
    /// d'analyse, jamais par le rendu.
    /// </summary>
    public static byte[]? Thumbnail(byte[] image)
    {
        try
        {
            using var stream = new MemoryStream(image);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            double scale = Math.Min(1, (double)ThumbnailSize / Math.Max(frame.PixelWidth, frame.PixelHeight));
            BitmapSource source = scale < 1 ? new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;
            var opaque = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
            var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(opaque));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or InvalidOperationException
            or ArgumentException or IOException)
        {
            return null;
        }
    }
}
