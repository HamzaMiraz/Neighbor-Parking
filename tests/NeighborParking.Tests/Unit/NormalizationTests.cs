using NeighborParking.Api.Common;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Auth;
using NeighborParking.Api.Features.Communities;

namespace NeighborParking.Tests.Unit;

public sealed class NormalizationTests
{
    [Theory]
    [InlineData("  Alice@Example.COM ", "alice@example.com")]
    [InlineData("bob@x.io", "bob@x.io")]
    [InlineData(null, "")]
    public void Email_is_trimmed_and_lowercased(string? input, string expected) =>
        Assert.Equal(expected, Normalize.Email(input));

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData("first.last+tag@sub.example.org", true)]
    [InlineData("no-at-sign.com", false)]
    [InlineData("a@b", false)]
    [InlineData("a b@c.com", false)]
    [InlineData("", false)]
    public void Email_validation(string email, bool valid) => Assert.Equal(valid, Normalize.IsValidEmail(email));

    [Fact]
    public void Email_longer_than_254_is_invalid() =>
        Assert.False(Normalize.IsValidEmail(new string('a', 250) + "@x.com"));

    [Theory]
    [InlineData("+880 1700-000001", "+8801700000001")]
    [InlineData("(555) 123.4567", "5551234567")]
    [InlineData("  +44 20 7946 0958 ", "+442079460958")]
    public void Phone_keeps_leading_plus_and_digits(string input, string expected)
    {
        var phone = Normalize.Phone(input);
        Assert.Equal(expected, phone);
        Assert.True(Normalize.IsValidPhone(phone));
    }

    [Theory]
    [InlineData("12345")]            // too short
    [InlineData("1234567890123456")] // 16 digits, too long
    [InlineData("555-CALL-NOW")]     // letters
    [InlineData("12+3456789")]       // plus in the middle
    [InlineData("555#1234567")]      // other symbol
    [InlineData("")]
    public void Invalid_phones_are_rejected(string input) =>
        Assert.False(Normalize.IsValidPhone(Normalize.Phone(input)));

    [Theory]
    [InlineData("  dhaka   metro-ga  12 ", "DHAKA METRO-GA 12")]
    [InlineData("abc-123", "ABC-123")]
    public void Plate_is_uppercased_and_whitespace_collapsed(string input, string expected)
    {
        var plate = Normalize.Plate(input);
        Assert.Equal(expected, plate);
        Assert.True(Normalize.IsValidPlate(plate));
    }

    [Theory]
    [InlineData("মেট্রো-গ ১২-৩৪৫৬")] // Bangla plate with vowel signs and virama (combining marks)
    [InlineData("ঢাকা-গ ১১")]
    [InlineData("МОСКВА 777")]
    [InlineData("東京 300")]
    public void Plates_in_other_scripts_are_valid(string input) =>
        Assert.True(Normalize.IsValidPlate(Normalize.Plate(input)), $"Plate '{input}' should be valid.");

    [Theory]
    [InlineData("A")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTU")] // 21 chars
    [InlineData("AB<script>")]
    [InlineData("AB_12")]
    public void Invalid_plates_are_rejected(string input) =>
        Assert.False(Normalize.IsValidPlate(Normalize.Plate(input)));

    [Theory]
    [InlineData("lake-2026", "LAKE2026")]
    [InlineData(" lake 2026 ", "LAKE2026")]
    [InlineData(null, "")]
    public void Community_code_strips_separators(string? input, string expected) =>
        Assert.Equal(expected, Normalize.CommunityCode(input));

    [Fact]
    public void Text_collapses_whitespace_and_blank_becomes_null()
    {
        Assert.Equal("Lakeview Residency", Normalize.Text("  Lakeview \t  Residency "));
        Assert.Null(Normalize.Text("   "));
        Assert.Null(Normalize.Text(null));
    }

    [Fact]
    public void Multiline_text_keeps_paragraphs_but_limits_blank_lines() =>
        Assert.Equal("line one\n\nline two", Normalize.MultilineText("  line   one \r\n\r\n\r\n\r\n line two  "));

    [Fact]
    public void Slot_key_is_case_insensitive() => Assert.Equal(Normalize.SlotKey(" a-1 "), Normalize.SlotKey("A-1"));
}

public sealed class FieldValidatorTests
{
    [Fact]
    public void Valid_input_does_not_throw()
    {
        var v = new FieldValidator().Length("Alice", "name", "Name", 2, 10).Check(true, "x", "never");
        Assert.True(v.IsValid);
        v.ThrowIfInvalid();
    }

    [Fact]
    public void Collects_every_field_error_into_one_422()
    {
        var v = new FieldValidator()
            .Length(null, "name", "Name", 2, 10)
            .Length("toolongvalue", "nick", "Nick", 2, 5)
            .Check(false, "nick", "Second problem.");
        var ex = Assert.Throws<AppException>(v.ThrowIfInvalid);
        Assert.Equal(422, ex.Status);
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(["Name is required."], ex.Errors!["name"]);
        Assert.Equal(2, ex.Errors["nick"].Length);
        Assert.Contains("between 2 and 5", ex.Errors["nick"][0], StringComparison.Ordinal);
    }
}

public sealed class EnumTextTests
{
    [Fact]
    public void Enums_map_to_screaming_snake_case()
    {
        Assert.Equal("ENTRY_GATE", EnumText<CellType>.ToText(CellType.EntryGate));
        Assert.Equal("NO_PARKING", EnumText<CellType>.ToText(CellType.NoParking));
        Assert.Equal("ADMIN_FORCE", EnumText<CheckInType>.ToText(CheckInType.AdminForce));
        Assert.Equal("MEMBER_REMOVAL", EnumText<CheckoutType>.ToText(CheckoutType.MemberRemoval));
        Assert.Equal("OWNER", EnumText<MembershipRole>.ToText(MembershipRole.Owner));
    }

    [Fact]
    public void Every_value_round_trips()
    {
        foreach (var value in Enum.GetValues<CellType>()) Assert.Equal(value, EnumText<CellType>.Parse(EnumText<CellType>.ToText(value)));
        foreach (var value in Enum.GetValues<MembershipStatus>()) Assert.Equal(value, EnumText<MembershipStatus>.Parse(EnumText<MembershipStatus>.ToText(value)));
        foreach (var value in Enum.GetValues<CheckoutType>()) Assert.Equal(value, EnumText<CheckoutType>.Parse(EnumText<CheckoutType>.ToText(value)));
    }

    [Fact]
    public void TryParse_is_lenient_about_case_and_whitespace_but_strict_about_names()
    {
        Assert.True(EnumText<CheckInType>.TryParse(" admin_force ", out var parsed));
        Assert.Equal(CheckInType.AdminForce, parsed);
        Assert.False(EnumText<MembershipRole>.TryParse("SUPERUSER", out _));
        Assert.False(EnumText<MembershipRole>.TryParse(null, out _));
        Assert.Throws<InvalidOperationException>(() => EnumText<CellType>.Parse("SWIMMING_POOL"));
    }
}

public sealed class CommunityCodeTests
{
    [Fact]
    public void Codes_are_eight_unambiguous_characters_and_vary()
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ2345679";
        var codes = Enumerable.Range(0, 500).Select(_ => CommunityEndpoints.NewCode()).ToList();
        foreach (var code in codes)
        {
            Assert.Equal(8, code.Length);
            Assert.All(code, c => Assert.Contains(c, alphabet));
            Assert.DoesNotContain(code, c => c is '0' or 'O' or '1' or 'I' or 'L');
        }
        Assert.True(codes.Distinct().Count() > 495, "Codes should be effectively unique.");
    }
}

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData("Passw0rd", true)]
    [InlineData("correct horse battery 9", true)]
    [InlineData("short1", false)]          // too short
    [InlineData("onlyletters", false)]     // no digit
    [InlineData("1234567890", false)]      // no letter
    public void Policy(string password, bool valid)
    {
        var v = new FieldValidator();
        AuthEndpoints.ValidatePassword(v, "password", password, "someone@example.com");
        Assert.Equal(valid, v.IsValid);
    }

    [Fact]
    public void Password_equal_to_email_is_rejected()
    {
        var v = new FieldValidator();
        AuthEndpoints.ValidatePassword(v, "password", "User1@Example.com", "user1@example.com");
        Assert.False(v.IsValid);
    }

    [Fact]
    public void Password_longer_than_128_is_rejected()
    {
        var v = new FieldValidator();
        AuthEndpoints.ValidatePassword(v, "password", new string('a', 128) + "1", "x@example.com");
        Assert.False(v.IsValid);
    }
}
