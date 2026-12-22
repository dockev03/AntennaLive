using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

/// <summary>
/// Ce que l'analyse de fond relit du fichier en plus de l'audio (MED-21, MED-22) : ISRC, label et langue (STA-02), puis l'image de
/// pochette intégrée aux tags ou, à défaut, <c>cover</c> / <c>folder</c> / <c>front</c> du dossier. Aucun accès réseau.
/// </summary>
public static class EmbeddedMetadata
{
    /// <summary>Au-delà, l'image est ignorée : une pochette d'un tel poids n'est pas une pochette.</summary>
    public const int MaxCoverBytes = 16 * 1024 * 1024;

    private static readonly string[] FolderNames = ["cover", "folder", "front", "album"];
    private static readonly string[] FolderExtensions = [".jpg", ".jpeg", ".png"];

    public static EmbeddedMedia Read(string path, CancellationToken token)
    {
        string? isrc = null;
        string? label = null;
        byte[]? cover = null;
        bool french = false;
        try
        {
            using var file = TagLib.File.Create(path);
            isrc = Isrc.Normalize(file.Tag.ISRC);
            label = AudioMetadata.Clean(file.Tag.Publisher);
            if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
                french = FrenchTrack.IsFrenchLanguage(TagLib.Id3v2.TextInformationFrame.Get(id3, "TLAN", false)?.Text);
            var pictures = file.Tag.Pictures
                .Where(picture => picture.Data.Count is > 0 and <= MaxCoverBytes)
                .OrderBy(picture => picture.Type == TagLib.PictureType.FrontCover ? 0 : 1)
                .ToArray();
            cover = pictures.FirstOrDefault()?.Data.Data;
        }
        catch (Exception error) when (error is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
            or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Les tags sont facultatifs : un fichier illisible ici est traité par l'analyse audio.
        }

        token.ThrowIfCancellationRequested();
        return new(isrc, label, cover ?? FolderCover(path), french);
    }

    private static byte[]? FolderCover(string path)
    {
        try
        {
            var folder = System.IO.Path.GetDirectoryName(path);
            if (folder is null || !Directory.Exists(folder))
                return null;
            foreach (string name in FolderNames)
                foreach (string extension in FolderExtensions)
                {
                    var candidate = System.IO.Path.Combine(folder, name + extension);
                    var info = new FileInfo(candidate);
                    if (info.Exists && info.Length is > 0 and <= MaxCoverBytes)
                        return File.ReadAllBytes(candidate);
                }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }
}
