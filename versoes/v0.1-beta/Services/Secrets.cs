using System.Security.Cryptography;
using System.Text;

namespace NanoLeaf;

/// <summary>
/// Conferência de senhas que não protegem dados (a senha de login do app e a senha de reset dela): guarda só um
/// "hash" lento (PBKDF2-SHA256, 200 mil voltas, sal próprio). A senha em si nunca é gravada.
/// </summary>
internal static class PasswordHash
{
    private const int Iterations = 200_000;

    /// <summary>Gera sal e hash (em base64) para gravar nas configurações.</summary>
    public static (string Salt, string Hash) Create(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(Compute(password, salt)));
    }

    public static bool Verify(string password, string? salt, string? hash)
    {
        if (string.IsNullOrEmpty(salt) || string.IsNullOrEmpty(hash)) return false;

        try
        {
            var expected = Convert.FromBase64String(hash);
            return CryptographicOperations.FixedTimeEquals(Compute(password, Convert.FromBase64String(salt)), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Compute(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
}
