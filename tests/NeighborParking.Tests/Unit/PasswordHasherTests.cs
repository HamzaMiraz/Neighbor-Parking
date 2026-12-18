using NeighborParking.Api.Security;

namespace NeighborParking.Tests.Unit;

public sealed class PasswordHasherTests
{
    private static readonly PasswordHasher Hasher = new();

    [Fact]
    public void Hash_round_trips_and_uses_argon2id_format()
    {
        var hash = Hasher.Hash("Passw0rd!");
        Assert.StartsWith("argon2id$v=19$m=19456,t=2,p=1$", hash, StringComparison.Ordinal);
        Assert.Equal(5, hash.Split('$').Length);
        Assert.True(Hasher.Verify("Passw0rd!", hash));
    }

    [Fact]
    public void Wrong_password_fails() => Assert.False(Hasher.Verify("Passw0rd?", Hasher.Hash("Passw0rd!")));

    [Fact]
    public void Same_password_gets_a_unique_salt() => Assert.NotEqual(Hasher.Hash("same-1"), Hasher.Hash("same-1"));

    [Fact]
    public void Maximum_length_and_unicode_passwords_work()
    {
        var longPassword = new string('x', 127) + "9";
        Assert.Equal(PasswordHasher.MaxLength, longPassword.Length);
        Assert.True(Hasher.Verify(longPassword, Hasher.Hash(longPassword)));
        // bcrypt would silently truncate at 72 bytes; Argon2 must distinguish the full input.
        Assert.False(Hasher.Verify(new string('x', 127) + "8", Hasher.Hash(longPassword)));
        Assert.True(Hasher.Verify("পাসওয়ার্ড১২৩", Hasher.Hash("পাসওয়ার্ড১২৩")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("bcrypt$v=19$m=19456,t=2,p=1$AAAA$AAAA")]
    [InlineData("argon2id$v=19$m=19456,t=2,p=1$***$***")]              // invalid base64
    [InlineData("argon2id$v=19$t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")] // missing memory parameter
    [InlineData("argon2id$v=19$m,t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")] // parameter without value
    [InlineData("argon2id$v=19$m=abc,t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")]
    public void Malformed_hashes_fail_closed_without_throwing(string? encoded) =>
        Assert.False(Hasher.Verify("Passw0rd!", encoded));
}
