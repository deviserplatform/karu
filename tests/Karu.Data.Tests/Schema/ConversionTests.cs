using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Tests.Schema;

public class ConversionTests
{
    private static readonly ReferenceTarget Brand = new("Catalogue.Brand", "catalogue_brand");
    private static readonly ReferenceTarget Supplier = new("Catalogue.Supplier", "catalogue_supplier");
    private static readonly ReferenceTarget Category = new("Catalogue.Category", "catalogue_category");

    private static FieldDef F(FieldType type, bool required = true, int precision = 12, int scale = 2,
        ReferenceTarget? target = null, string? defaultValue = null, string name = "value") =>
        new(name, type, type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            new Label(name, name), required,
            enumValues: type == FieldType.Enum ? ["A", "B"] : null,
            precision: precision, scale: scale,
            target: type == FieldType.Ref ? target ?? Brand : null,
            defaultValue: defaultValue);

    private static Conversion Classify(FieldDef old, FieldDef @new) => Conversions.Classify(old, @new);

    // Row: same type, same precision/scale, same target → Same.
    [Theory]
    [InlineData(FieldType.String)]
    [InlineData(FieldType.Int)]
    [InlineData(FieldType.Decimal)]
    [InlineData(FieldType.Bool)]
    [InlineData(FieldType.Date)]
    [InlineData(FieldType.DateTime)]
    [InlineData(FieldType.Enum)]
    [InlineData(FieldType.Ref)]
    public void Same_type_is_Same(FieldType type) =>
        Assert.Equal(new Conversion(ConversionKind.Same, null, null), Classify(F(type), F(type)));

    [Fact]
    public void Renamed_field_of_the_same_type_is_Same() =>
        Assert.Equal(new Conversion(ConversionKind.Same),
            Classify(F(FieldType.Int, name: "warrantyMonths"), F(FieldType.Int, name: "warrantyPeriod")));

    // Row: int → decimal → Cast.
    [Fact]
    public void Int_to_decimal_is_Cast() =>
        Assert.Equal(new Conversion(ConversionKind.Cast), Classify(F(FieldType.Int), F(FieldType.Decimal)));

    // Row: int, decimal, bool, date, dateTime → string → Cast.
    [Theory]
    [InlineData(FieldType.Int)]
    [InlineData(FieldType.Decimal)]
    [InlineData(FieldType.Bool)]
    [InlineData(FieldType.Date)]
    [InlineData(FieldType.DateTime)]
    public void Non_reference_type_to_string_is_Cast(FieldType from) =>
        Assert.Equal(new Conversion(ConversionKind.Cast), Classify(F(from), F(FieldType.String)));

    // Row: string → enum, enum → string → Same (both stored as text).
    [Fact]
    public void String_to_enum_is_Same() =>
        Assert.Equal(new Conversion(ConversionKind.Same), Classify(F(FieldType.String), F(FieldType.Enum)));

    [Fact]
    public void Enum_to_string_is_Same() =>
        Assert.Equal(new Conversion(ConversionKind.Same), Classify(F(FieldType.Enum), F(FieldType.String)));

    // Row: decimal → decimal, scale and integer digits do not shrink → Cast.
    [Theory]
    [InlineData(15, 2)]
    [InlineData(13, 3)]
    [InlineData(20, 6)]
    public void Wider_decimal_is_Cast(int precision, int scale) =>
        Assert.Equal(new Conversion(ConversionKind.Cast),
            Classify(F(FieldType.Decimal, precision: 12, scale: 2), F(FieldType.Decimal, precision: precision, scale: scale)));

    // Row: decimal → decimal otherwise → Review "decimal 12,2 to 12,1".
    [Theory]
    [InlineData(12, 1, "decimal 12,2 to 12,1")]
    [InlineData(11, 2, "decimal 12,2 to 11,2")]
    [InlineData(12, 3, "decimal 12,2 to 12,3")]
    public void Narrower_decimal_is_Review(int precision, int scale, string reason) =>
        Assert.Equal(new Conversion(ConversionKind.Review, reason),
            Classify(F(FieldType.Decimal, precision: 12, scale: 2), F(FieldType.Decimal, precision: precision, scale: scale)));

    // Row: ref → ref with another target → Review.
    [Fact]
    public void Ref_to_another_target_is_Review() =>
        Assert.Equal(new Conversion(ConversionKind.Review, "ref Catalogue.Brand to ref Catalogue.Supplier"),
            Classify(F(FieldType.Ref, target: Brand), F(FieldType.Ref, target: Supplier)));

    [Fact]
    public void Ref_to_the_same_target_is_Same() =>
        Assert.Equal(new Conversion(ConversionKind.Same),
            Classify(F(FieldType.Ref, target: Brand), F(FieldType.Ref, target: new("Catalogue.Brand", "catalogue_brand"))));

    // Row: anything else, including any change to or from ref → Review "<old> to <new>".
    [Theory]
    [InlineData(FieldType.Enum, FieldType.Ref, "enum to ref")]
    [InlineData(FieldType.String, FieldType.Int, "string to int")]
    [InlineData(FieldType.Ref, FieldType.Int, "ref to int")]
    [InlineData(FieldType.Ref, FieldType.String, "ref to string")]
    [InlineData(FieldType.Int, FieldType.Ref, "int to ref")]
    [InlineData(FieldType.Decimal, FieldType.Int, "decimal to int")]
    [InlineData(FieldType.String, FieldType.DateTime, "string to dateTime")]
    [InlineData(FieldType.Bool, FieldType.Int, "bool to int")]
    [InlineData(FieldType.Date, FieldType.DateTime, "date to dateTime")]
    [InlineData(FieldType.Int, FieldType.Enum, "int to enum")]
    public void Other_changes_are_Review(FieldType from, FieldType to, string reason) =>
        Assert.Equal(new Conversion(ConversionKind.Review, reason), Classify(F(from), F(to, target: Category)));

    // required beside the type conversion.
    [Fact]
    public void Optional_enum_with_a_default_made_required_fills_nulls_with_the_default() =>
        Assert.Equal(new Conversion(ConversionKind.Same, null, "A"),
            Classify(F(FieldType.Enum, required: false, defaultValue: "A"), F(FieldType.Enum, defaultValue: "A")));

    [Fact]
    public void Optional_string_made_a_required_enum_with_a_default_fills_nulls() =>
        Assert.Equal(new Conversion(ConversionKind.Same, null, "B"),
            Classify(F(FieldType.String, required: false), F(FieldType.Enum, defaultValue: "B")));

    [Fact]
    public void Optional_to_required_without_an_enum_default_has_no_fill()
    {
        Assert.Equal(new Conversion(ConversionKind.Same),
            Classify(F(FieldType.String, required: false), F(FieldType.String)));
        Assert.Equal(new Conversion(ConversionKind.Same),
            Classify(F(FieldType.Enum, required: false), F(FieldType.Enum)));
    }

    [Fact]
    public void Required_to_optional_and_already_required_have_no_fill()
    {
        Assert.Equal(new Conversion(ConversionKind.Same),
            Classify(F(FieldType.Enum, defaultValue: "A"), F(FieldType.Enum, required: false, defaultValue: "A")));
        Assert.Equal(new Conversion(ConversionKind.Same),
            Classify(F(FieldType.Enum, defaultValue: "A"), F(FieldType.Enum, defaultValue: "A")));
    }

    // Add-column fill rule.
    [Theory]
    [InlineData(FieldType.String)]
    [InlineData(FieldType.Int)]
    [InlineData(FieldType.Enum)]
    [InlineData(FieldType.Ref)]
    public void Optional_added_field_is_filled_with_null(FieldType type) =>
        Assert.Equal(new FillNull(), Conversions.Fill(F(type, required: false)));

    [Fact]
    public void Optional_enum_with_a_default_is_still_filled_with_null() =>
        Assert.Equal(new FillNull(), Conversions.Fill(F(FieldType.Enum, required: false, defaultValue: "A")));

    [Fact]
    public void Required_enum_with_a_default_is_filled_with_its_value() =>
        Assert.Equal(new FillValue("A"), Conversions.Fill(F(FieldType.Enum, defaultValue: "A")));

    [Theory]
    [InlineData(FieldType.String)]
    [InlineData(FieldType.Enum)]
    [InlineData(FieldType.Ref)]
    public void Other_required_fields_need_a_reviewed_value(FieldType type) =>
        Assert.Equal(new FillReview("value for existing rows"), Conversions.Fill(F(type)));
}
