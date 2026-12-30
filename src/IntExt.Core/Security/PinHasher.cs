using System.Security.Cryptography;

namespace IntExt.Core.Security;

/// <summary>PIN salvato come hash PBKDF2-SHA256 con sale casuale: il PIN in chiaro non viene mai scritto su disco.</summary>
public sealed record PinHash(string Salt, string Hash, int Iterations)
{
    public const int DefaultIterations = 200_000;
    public const int MinLength = 4;
    public const int MaxLength = 12;

    public static bool IsValidPin(string? pin) =>
        pin is { Length: >= MinLength and <= MaxLength } && pin.All(char.IsAsciiDigit);

    public static PinHash Create(string pin, int iterations = DefaultIterations)
    {
        if (!IsValidPin(pin)) throw new ArgumentException(L.T("pin-hasher.pin-must-have-to-digits", MinLength, MaxLength), nameof(pin));
        var salt = RandomNumberGenerator.GetBytes(16);
        return new PinHash(Convert.ToBase64String(salt), Convert.ToBase64String(Derive(pin, salt, iterations)), iterations);
    }

    public bool Verify(string? pin)
    {
        if (pin is null) return false;
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(Salt);
            expected = Convert.FromBase64String(Hash);
        }
        catch (FormatException)
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(Derive(pin, salt, Iterations), expected);
    }

    private static byte[] Derive(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, 32);
}
