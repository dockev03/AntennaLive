using System.Text;

namespace AntennaLive.Core;

/// <summary>
/// Recherche tolérante aux fautes (MED-26), sans paquet : distance de Damerau-Levenshtein bornée sur des mots normalisés
/// (sans casse ni accents) et clé phonétique française simple. Fonctions pures, appelées hors du thread de l'interface.
/// </summary>
public static class FuzzyText
{
    /// <summary>Fautes tolérées selon la longueur du mot cherché : aucune sous 4 lettres, une dès 4, deux dès 8.</summary>
    public static int MaxEdits(int length) => length switch { < 4 => 0, < 8 => 1, _ => 2 };

    /// <summary>Mots normalisés d'un texte (voir <see cref="MediaIdentity.Normalize"/>).</summary>
    public static string[] Tokens(string? text) =>
        MediaIdentity.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Distance d'édition optimale (insertion, suppression, substitution, transposition de deux lettres voisines) ;
    /// <c>max + 1</c> dès qu'elle dépasse <paramref name="max"/>.
    /// </summary>
    public static int Distance(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max)
            return max + 1;
        var previous2 = new int[b.Length + 1];
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            int best = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int value = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    value = Math.Min(value, previous2[j - 2] + 1);
                current[j] = value;
                best = Math.Min(best, value);
            }
            if (best > max)
                return max + 1;
            (previous2, previous, current) = (previous, current, previous2);
        }
        return Math.Min(previous[b.Length], max + 1);
    }

    /// <summary>
    /// Vrai si le mot cherché (déjà normalisé) ressemble à ce mot du texte : à quelques fautes près, en début de mot
    /// (frappe en cours) ou avec la même prononciation. Aucune tolérance sous 4 lettres.
    /// </summary>
    public static bool Resembles(string word, string token)
    {
        int max = MaxEdits(word.Length);
        if (max == 0)
            return false;
        if (Distance(word, token, max) <= max)
            return true;
        if (token.Length > word.Length && Distance(word, token[..word.Length], max) <= max)
            return true;
        string key = PhoneticKey(word), tokenKey = PhoneticKey(token);
        return key.Length >= 3 && (key == tokenKey || (tokenKey.Length > key.Length && tokenKey.StartsWith(key, StringComparison.Ordinal)));
    }

    /// <summary>Vrai si l'un des mots du texte ressemble au mot cherché.</summary>
    public static bool ResemblesAny(string word, IReadOnlyList<string> tokens)
    {
        foreach (string token in tokens)
            if (Resembles(word, token))
                return true;
        return false;
    }

    /// <summary>Clé phonétique d'un mot normalisé : « Mylène » et « Milène », « désenchantée » et « desenchante » se rejoignent.</summary>
    public static string PhoneticKey(string word)
    {
        var s = new StringBuilder(word.Length + 2);
        s.Append(word);
        s.Replace("ph", "f").Replace("qu", "k").Replace("ck", "k").Replace("ch", "s").Replace("sh", "s")
            .Replace("eau", "o").Replace("au", "o").Replace("ai", "e").Replace("ei", "e").Replace("ou", "u")
            .Replace("gu", "g").Replace("y", "i").Replace("w", "v").Replace("z", "s").Replace("h", "");
        var result = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == 'c')
                c = next is 'e' or 'i' ? 's' : 'k';
            else if (c == 'g' && next is 'e' or 'i')
                c = 'j';
            else if (c == 'q')
                c = 'k';
            if (result.Length > 0 && result[^1] == c && char.IsLetter(c))
                continue;
            result.Append(c);
        }
        // Terminaisons muettes : un « s », « t », « x », « d » ou « z » final, puis un « e » final.
        if (result.Length > 3 && result[^1] is 's' or 't' or 'x' or 'd')
            result.Length--;
        if (result.Length > 3 && result[^1] == 'e')
            result.Length--;
        return result.ToString();
    }
}
