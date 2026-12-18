using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace NeighborParking.Api.Security;

/// <summary>
/// Argon2id password hashing (OWASP recommended parameters: 19 MiB memory, 2 iterations, 1 lane).
/// Format: argon2id$v=19$m=19456,t=2,p=1$&lt;salt b64&gt;$&lt;hash b64&gt;
/// </summary>
public sealed class PasswordHasher
{
    private const int MemoryKiB = 19_456;
    private const int Iterations = 2;
    private const int Parallelism = 1;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public const int MinLength = 8;
    public const int MaxLength = 128;

    // A precomputed hash used when an account does not exist, so login timing
    // does not reveal whether an email is registered.
    private readonly Lazy<string> _dummyHash;

    public PasswordHasher() => _dummyHash = new Lazy<string>(() => Hash("not-a-real-password-" + Guid.NewGuid()));

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Compute(password, salt, MemoryKiB, Iterations, Parallelism);
        return $"argon2id$v=19$m={MemoryKiB},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool Verify(string password, string? encoded)
    {
        if (string.IsNullOrEmpty(encoded))
        {
            Verify(password, _dummyHash.Value);
            return false;
        }

        try
        {
            var parts = encoded.Split('$');
            if (parts.Length != 5 || parts[0] != "argon2id") return false;
            var parameters = parts[2].Split(',').Select(p => p.Split('=')).ToDictionary(p => p[0], p => int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture));
            var salt = Convert.FromBase64String(parts[3]);
            var expected = Convert.FromBase64String(parts[4]);
            var actual = Compute(password, salt, parameters["m"], parameters["t"], parameters["p"], expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (Exception ex) when (ex is FormatException or KeyNotFoundException or IndexOutOfRangeException or OverflowException or ArgumentException)
        {
            // A corrupt or foreign hash format fails closed instead of surfacing as a server error.
            return false;
        }
    }

    /// <summary>Runs a full verification against a dummy hash to equalize timing.</summary>
    public void SimulateVerify(string password) => Verify(password, _dummyHash.Value);

    private static byte[] Compute(string password, byte[] salt, int memoryKiB, int iterations, int parallelism, int length = HashBytes)
    {
        using var argon = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memoryKiB,
            Iterations = iterations,
            DegreeOfParallelism = parallelism,
        };
        return argon.GetBytes(length);
    }
}
