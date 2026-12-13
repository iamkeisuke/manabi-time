using System.Security.Cryptography;

namespace ManabiTime.Configuration;

internal static class PinHasher
{
    public const int MinLength = 4;
    public const int MaxLength = 8;

    private const int Iterations = 100_000;

    public static bool IsValidFormat(string pin) => pin.Length is >= MinLength and <= MaxLength && pin.All(char.IsAsciiDigit);

    public static (string Salt, string Hash) Hash(string pin)
    {
        if (!IsValidFormat(pin))
        {
            throw new ArgumentException($"PIN must be {MinLength}-{MaxLength} digits.", nameof(pin));
        }

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(Derive(pin, salt)));
    }

    public static bool Verify(string pin, string salt, string hash)
    {
        if (!IsValidFormat(pin))
        {
            return false;
        }

        byte[] expected = Convert.FromBase64String(hash);
        return CryptographicOperations.FixedTimeEquals(Derive(pin, Convert.FromBase64String(salt)), expected);
    }

    private static byte[] Derive(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, 32);
}
