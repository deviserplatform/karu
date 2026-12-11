using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

public class RecordKeyTests
{
    const string SampleUuid = "0b8f1e2a-4c3d-4e5f-8a9b-0c1d2e3f4a5b";

    // ---- 1.1 single keys

    [Theory]
    [InlineData("1")]
    [InlineData("10248")]
    [InlineData("9223372036854775807")]
    public void Canonical_integers_are_accepted(string text)
    {
        Assert.True(RecordKey.TryParse(text, RecordKeyPartType.Integer, out var key));
        Assert.Equal(text, key!.Text);
        Assert.Equal(text, key.ToString());
        Assert.Equal(long.Parse(text), key.AsInt64());
        Assert.False(key.IsComposite);
        Assert.Equal([RecordKeyPartType.Integer], key.Types);
        Assert.Equal(RecordKey.Of(long.Parse(text)), key);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("007")]
    [InlineData(" 7")]
    [InlineData("7 ")]
    [InlineData("9223372036854775808")]
    [InlineData("99999999999999999999")]
    [InlineData("")]
    [InlineData("1.0")]
    [InlineData("1e2")]
    [InlineData("٣")] // an Arabic-Indic digit
    [InlineData(null)]
    public void Other_integer_texts_are_refused(string? text)
    {
        Assert.False(RecordKey.TryParse(text, RecordKeyPartType.Integer, out var key));
        Assert.Null(key);
        Assert.Throws<FormatException>(() => RecordKey.Parse(text!, RecordKeyPartType.Integer));
    }

    [Fact]
    public void A_lowercase_uuid_is_accepted()
    {
        Assert.True(RecordKey.TryParse(SampleUuid, RecordKeyPartType.Uuid, out var key));
        Assert.Equal(SampleUuid, key!.Text);
        Assert.Equal(Guid.Parse(SampleUuid), key.AsGuid());
        Assert.Equal(RecordKey.Of(Guid.Parse(SampleUuid)), key);
    }

    [Theory]
    [InlineData("0B8F1E2A-4C3D-4E5F-8A9B-0C1D2E3F4A5B")] // uppercase
    [InlineData("{0b8f1e2a-4c3d-4e5f-8a9b-0c1d2e3f4a5b}")] // braces
    [InlineData("0b8f1e2a4c3d4e5f8a9b0c1d2e3f4a5b")] // no hyphens
    [InlineData("0b8f1e2a-4c3d-4e5f-8a9b-0c1d2e3f4a5")] // short
    [InlineData(" 0b8f1e2a-4c3d-4e5f-8a9b-0c1d2e3f4a5b")]
    [InlineData("0b8f1e2a-4c3d-4e5f-8a9b-0c1d2e3f4a5g")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_uuid_texts_are_refused(string? text)
    {
        Assert.False(RecordKey.TryParse(text, RecordKeyPartType.Uuid, out _));
        Assert.Throws<FormatException>(() => RecordKey.Parse(text!, RecordKeyPartType.Uuid));
    }

    [Fact]
    public void The_empty_uuid_is_a_valid_key_with_lowercase_text()
    {
        var key = RecordKey.Of(Guid.Empty);
        Assert.Equal("00000000-0000-0000-0000-000000000000", key.Text);
        Assert.True(RecordKey.TryParse(key.Text, RecordKeyPartType.Uuid, out var back));
        Assert.Equal(key, back);
    }

    [Fact]
    public void Of_a_guid_writes_lowercase_text()
    {
        var guid = Guid.Parse("0B8F1E2A-4C3D-4E5F-8A9B-0C1D2E3F4A5B");
        Assert.Equal(SampleUuid, RecordKey.Of(guid).Text);
    }

    [Theory]
    [InlineData("EU/WEST,2")]
    [InlineData("A B")]
    [InlineData("%")]
    [InlineData("Zürich")]
    [InlineData("😀")]
    [InlineData(" padded ")]
    [InlineData("007")]
    public void Strings_are_accepted_as_is(string text)
    {
        Assert.True(RecordKey.TryParse(text, RecordKeyPartType.String, out var key));
        Assert.Equal(text, key!.Text);
        Assert.Equal(text, key.AsString());
        Assert.Equal(RecordKey.Of(text), key);
        Assert.Equal(text, RecordKey.Parse(text, RecordKeyPartType.String).Text);
    }

    [Fact]
    public void The_empty_string_is_refused()
    {
        Assert.False(RecordKey.TryParse("", RecordKeyPartType.String, out _));
        Assert.False(RecordKey.TryParse(null, RecordKeyPartType.String, out _));
        Assert.Throws<FormatException>(() => RecordKey.Parse("", RecordKeyPartType.String));
        Assert.Throws<ArgumentException>(() => RecordKey.Of(""));
        Assert.Throws<ArgumentNullException>(() => RecordKey.Of((string)null!));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void Of_long_below_one_throws(long value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordKey.Of(value));

    [Fact]
    public void Implicit_conversions_round_trip_a_long()
    {
        RecordKey key = 7L;
        long back = key;
        Assert.Equal("7", key.Text);
        Assert.Equal(7L, back);
        Assert.Throws<ArgumentOutOfRangeException>(() => { RecordKey bad = 0L; GC.KeepAlive(bad); });
    }

    [Fact]
    public void An_int_argument_is_an_integer_key()
    {
        Assert.Equal(RecordKey.Of(5L), RecordKey.Of(5));
        Assert.Equal(RecordKeyPartType.Integer, RecordKey.Of(5).Types[0]);
    }

    [Fact]
    public void A_uuid_key_does_not_convert_to_long()
    {
        var key = RecordKey.Of(Guid.Parse(SampleUuid));
        var ex = Assert.Throws<InvalidCastException>(() => (long)key);
        Assert.Contains("uuid", ex.Message);
        Assert.Throws<InvalidCastException>(() => key.AsInt64());
        Assert.Throws<InvalidCastException>(() => key.AsString());
    }

    [Fact]
    public void A_string_key_does_not_convert_to_long_or_guid()
    {
        var key = RecordKey.Of("7");
        var ex = Assert.Throws<InvalidCastException>(() => (long)key);
        Assert.Contains("string", ex.Message);
        Assert.Throws<InvalidCastException>(() => key.AsGuid());
    }

    [Fact]
    public void Equality_compares_type_and_ordinal_text()
    {
        var number = RecordKey.Of(7);
        var text = RecordKey.Of("7");
        Assert.NotEqual(number, text); // same text, different type
        Assert.Equal(RecordKey.Of("abc"), RecordKey.Of("abc"));
        Assert.True(RecordKey.Of("abc") == RecordKey.Of("abc"));
        Assert.True(RecordKey.Of("abc") != RecordKey.Of("ABC"));
        Assert.Equal(RecordKey.Of("abc").GetHashCode(), RecordKey.Of("abc").GetHashCode());
        Assert.NotEqual(number.GetHashCode(), text.GetHashCode());
        Assert.True((RecordKey?)null == (RecordKey?)null);
        Assert.False(number == null);
        Assert.False(number.Equals((object?)null));
        Assert.Single(new HashSet<RecordKey> { RecordKey.Of(1), RecordKey.Of(1L) });
    }

    [Fact]
    public void Of_parts_with_one_part_is_a_single_key()
    {
        Assert.Equal(RecordKey.Of(3L), RecordKey.Of(new object[] { 3 }));
        Assert.Equal(RecordKey.Of("x"), RecordKey.Of(new object[] { RecordKey.Of("x") }));
        Assert.False(RecordKey.Of(new object[] { "A,B" }).IsComposite);
        Assert.Equal("A,B", RecordKey.Of(new object[] { "A,B" }).Text); // a single string is not escaped
    }

    [Fact]
    public void Of_parts_refuses_bad_parts()
    {
        Assert.Throws<ArgumentException>(() => RecordKey.Of(Array.Empty<object>()));
        Assert.Throws<ArgumentException>(() => RecordKey.Of("a", 1.5));
        Assert.Throws<ArgumentException>(() => RecordKey.Of("a", null!));
        Assert.Throws<ArgumentException>(() => RecordKey.Of("a", ""));
        Assert.Throws<ArgumentException>(() => RecordKey.Of("a", RecordKey.Of("b", "c")));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordKey.Of("a", 0));
    }

    // ---- 1.2 composite keys

    [Fact]
    public void A_composite_key_escapes_comma_and_percent()
    {
        var key = RecordKey.Of("A,B", 1);
        Assert.Equal("A%2CB,1", key.Text);
        Assert.True(key.IsComposite);
        Assert.Equal([RecordKeyPartType.String, RecordKeyPartType.Integer], key.Types);
        Assert.Equal(new object[] { "A,B", 1L }, key.Parts);
        Assert.Equal("50%25,x", RecordKey.Of("50%", "x").Text);
        Assert.Throws<InvalidCastException>(() => key.AsInt64());
        Assert.Throws<InvalidCastException>(() => key.AsString());
    }

    [Fact]
    public void A_composite_key_may_hold_a_uuid_and_a_key_part()
    {
        var key = RecordKey.Of(Guid.Parse(SampleUuid), RecordKey.Of(9));
        Assert.Equal($"{SampleUuid},9", key.Text);
        Assert.Equal([RecordKeyPartType.Uuid, RecordKeyPartType.Integer], key.Types);
    }

    [Theory]
    [InlineData("A,B", 1)]
    [InlineData("50%", "x")]
    [InlineData("%2C", "%25")]
    [InlineData(",", ",")]
    [InlineData("a b ü😀", 12)]
    public void Composite_keys_round_trip_through_TryParse(object first, object second)
    {
        var key = RecordKey.Of(first, second);
        Assert.True(RecordKey.TryParse(key.Text, key.Types, out var back));
        Assert.Equal(key, back);
        Assert.Equal(key.Parts, back!.Parts);
        Assert.Equal(key.Text, back.Text);
    }

    [Fact]
    public void A_composite_with_a_uuid_round_trips()
    {
        var key = RecordKey.Of("x,y", Guid.Parse(SampleUuid), 5L);
        Assert.True(RecordKey.TryParse(key.Text, key.Types, out var back));
        Assert.Equal(key, back);
    }

    [Theory]
    [InlineData("10248")] // wrong count: one part for two types
    [InlineData("1,2,3")] // too many
    [InlineData("A%2cB,1")] // lowercase hex
    [InlineData("A%41,1")] // an escape other than %25 / %2C
    [InlineData("A%,1")] // lone percent inside
    [InlineData("A,1%")] // trailing percent
    [InlineData("A,1%2")] // truncated escape
    [InlineData(",1")] // empty part
    [InlineData("A,")] // empty part
    [InlineData("A,01")] // non-canonical integer
    [InlineData("A,0")]
    [InlineData("A,-1")]
    [InlineData("A, 1")]
    [InlineData("")]
    [InlineData(null)]
    public void Bad_composite_texts_are_refused(string? text)
    {
        var types = new[] { RecordKeyPartType.String, RecordKeyPartType.Integer };
        Assert.False(RecordKey.TryParse(text, types, out var key));
        Assert.Null(key);
    }

    [Fact]
    public void Wrong_part_count_is_refused()
    {
        Assert.False(RecordKey.TryParse("10248", [RecordKeyPartType.Integer, RecordKeyPartType.Integer], out _));
        Assert.False(RecordKey.TryParse("10248,1,2", [RecordKeyPartType.Integer, RecordKeyPartType.Integer], out _));
        Assert.True(RecordKey.TryParse("10248,1", [RecordKeyPartType.Integer, RecordKeyPartType.Integer], out var ok));
        Assert.Equal("10248,1", ok!.Text);
        Assert.False(RecordKey.TryParse("1", Array.Empty<RecordKeyPartType>(), out _));
    }

    [Fact]
    public void One_type_in_the_list_parses_a_single_key_unescaped()
    {
        Assert.True(RecordKey.TryParse("A,B", [RecordKeyPartType.String], out var key));
        Assert.False(key!.IsComposite);
        Assert.Equal("A,B", key.AsString());
    }

    [Fact]
    public void A_composite_with_an_uppercase_uuid_part_is_refused()
    {
        var types = new[] { RecordKeyPartType.Uuid, RecordKeyPartType.Integer };
        Assert.False(RecordKey.TryParse($"{SampleUuid.ToUpperInvariant()},1", types, out _));
        Assert.True(RecordKey.TryParse($"{SampleUuid},1", types, out _));
    }
}
