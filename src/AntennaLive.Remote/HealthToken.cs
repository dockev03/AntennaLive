using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace AntennaLive.Remote;

/// <summary>Jeton de la supervision (INS-05, ADR-83) : 256 bits aléatoires, seule son empreinte SHA-256 est conservée.</summary>
public static class HealthToken
{
    private const string Scheme = "Bearer ";

    public static (string Token, string Hash) Create()
    {
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    public static string Hash(string token) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Vrai si l'en-tête <c>Authorization</c> porte le jeton. Comparaison en temps constant.</summary>
    public static bool Matches(string? authorization, string? hash) =>
        hash is not null && authorization is not null && authorization.Length <= 200 &&
        authorization.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) &&
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(authorization[Scheme.Length..].Trim())), Encoding.ASCII.GetBytes(hash));
}
