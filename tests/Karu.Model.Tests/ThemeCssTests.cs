using Karu.Model.Diagnostics;
using Karu.Model.Themes;

namespace Karu.Model.Tests;

/// <summary>The line grammar of theme stylesheets (add-backoffice-shell design D8, task 3.3). Pure text in, positioned
/// KARU608 diagnostics out; no file system and no database.</summary>
public class ThemeCssTests
{
    const string File = "themes/brand/theme.css";

    static List<string> Errors(string css) =>
        ThemeCss.Validate(File, css).Select(d => $"{d.Line}:{d.Col} {Reason(d)}").ToList();

    static string Reason(Diagnostic d)
    {
        Assert.Equal(Codes.ThemeCssLine, d.Code);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(File, d.File);
        const string prefix = "theme CSS: ", suffix = "; only custom-property declarations inside :root and [data-theme=\"dark\"] blocks are allowed";
        Assert.StartsWith(prefix, d.Message);
        Assert.EndsWith(suffix, d.Message);
        return d.Message[prefix.Length..^suffix.Length];
    }

    static string Decl(string value) => $":root {{\n  --a: {value}\n}}\n";

    [Fact]
    public void Codes_are_reserved_and_the_message_has_the_exact_contract()
    {
        Assert.Equal("KARU607", Codes.ThemeResource);
        Assert.Equal("KARU608", Codes.ThemeCssLine);
        Assert.Equal("theme CSS: value is not allowed; only custom-property declarations inside :root and [data-theme=\"dark\"] blocks are allowed",
            ThemeCss.Message(ThemeCss.ValueNotAllowed));
        Assert.Equal(["selector is not allowed", "property must be a custom property", "expected one declaration ending in ';'",
            "value is not allowed", "block is not closed", "comment is not closed", "unexpected closing brace"], ThemeCss.Reasons);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("   \n\t\n")]
    [InlineData("/* only a comment */\n")]
    [InlineData(":root {\n}\n")]
    [InlineData(":root{\n  --a: 1;\n}")]
    [InlineData(":root {\n  --color-primary-600: #0b5cad;\n}\n[data-theme=\"dark\"] {\n  --color-primary-600: #6aa9e9;\n}\n")]
    [InlineData("\uFEFF:root {\n  --a: 1;\n}\n")]
    [InlineData(":root {\r\n  --a: 1;\r\n}\r\n[data-theme=\"dark\"]   {\r\n\t--a: 2;\r\n}\r\n")]
    [InlineData("/* one\n   two\n   three */\n:root {\n  /* inside\n  a block */\n  --a: 1;\n}\n")]
    [InlineData(":root {\n  --a: 1;\n  --a: 2;\n}\n:root {\n  --a: 3;\n}\n")]
    [InlineData(":root {\n  --font-sans: \"Inter\", 'Segoe UI', system-ui, sans-serif;\n}\n")]
    [InlineData(":root {\n  --font-sans: \"O'Brien Sans\", 'A \"Quoted\" Family', sans-serif;\n}\n")]
    [InlineData(":root {\n  --c: rgb(10 20 30 / 50%);\n  --d: RGBA(10, 20, 30, .5);\n  --e: hsl(210 50% 40%);\n  --f: hsla(210, 50%, 40%, 0.5);\n}\n")]
    [InlineData(":root {\n  --c: oklch(0.5 0.1 200);\n  --d: oklab(0.5 0.1 0.1);\n  --e: lab(50% 10 10);\n  --f: lch(50% 10 10);\n  --g: color(srgb 1 0 0);\n}\n")]
    [InlineData(":root {\n  --c: color-mix(in oklab, var(--a) 20%, white);\n  --d: Var(--b);\n  --e: calc((1rem + 2px) / 3);\n  --f: min(1px, 2px);\n  --g: max(1px, 2px);\n  --h: clamp(1rem, 2vw, 3rem);\n}\n")]
    [InlineData(":root {\n  --color-scheme: dark;\n  --_x-1: +1.5em;\n}\n")]
    public void Supported_forms_are_accepted(string css) => Assert.Empty(Errors(css));

    [Fact]
    public void BOM_LF_and_CRLF_report_identical_positions()
    {
        var lf = ":root {\n  color: red;\n  --b: url(x);\n}\n";
        var expected = Errors(lf);
        Assert.Equal(["2:3 property must be a custom property", "3:8 value is not allowed"], expected);
        Assert.Equal(expected, Errors(lf.Replace("\n", "\r\n")));
        Assert.Equal(expected, Errors("\uFEFF" + lf));
        Assert.Equal(expected, Errors("\uFEFF" + lf.Replace("\n", "\r\n")));
    }

    [Theory]
    [InlineData("body {\n  --a: 1;\n}\n", "1:1 selector is not allowed")]
    [InlineData("  body {\n}\n", "1:3 selector is not allowed")]
    [InlineData(":root, :root {\n}\n", "1:6 selector is not allowed")]
    [InlineData(":root { --a: 1; }\n", "1:9 selector is not allowed")]
    [InlineData(":root {--a: 1;}\n", "1:8 selector is not allowed")]
    [InlineData("[data-theme='dark'] {\n}\n", "1:13 selector is not allowed")]
    [InlineData("[data-theme=\"dark\"], :root {\n}\n", "1:20 selector is not allowed")]
    [InlineData("[data-theme=\"light\"] {\n}\n", "1:14 selector is not allowed")]
    [InlineData(":ROOT {\n}\n", "1:2 selector is not allowed")]
    [InlineData(":root {x\n}\n", "1:8 selector is not allowed")]
    [InlineData(":rooty {\n}\n", "1:6 selector is not allowed")]
    [InlineData(":root\n", "1:6 selector is not allowed")]
    [InlineData("--a: 1;\n", "1:1 selector is not allowed")]
    [InlineData("@media (x) {\n  :root {\n  }\n}\n", "1:1 selector is not allowed")]
    [InlineData("@import \"x.css\";\n", "1:1 selector is not allowed")]
    [InlineData("}\n", "1:1 unexpected closing brace")]
    [InlineData(":root {\n}\n  }\n", "3:3 unexpected closing brace")]
    public void Other_selectors_and_top_level_lines_are_refused(string css, string expected) =>
        Assert.Equal([expected], Errors(css));

    [Fact]
    public void An_invalid_block_is_skipped_so_its_lines_do_not_cascade()
    {
        Assert.Equal(["1:1 selector is not allowed"], Errors("body {\n  color: red;\n  background: url(x);\n  a { b: c }\n}\n"));
        Assert.Equal(["1:1 selector is not allowed", "8:1 selector is not allowed"],
            Errors("@media (x) {\n  .a {\n    --b: 1;\n  }\n}\n:root {\n}\nhtml {\n}\n"));
        Assert.Equal(["1:1 selector is not allowed", "6:1 selector is not allowed"],
            Errors("body {\n  color: red;\n}\n:root {\n}\nhtml {\n}\n"));
    }

    [Fact]
    public void Two_invalid_blocks_are_both_reported_once()
    {
        Assert.Equal(["1:1 selector is not allowed", "4:1 selector is not allowed"], Errors("body {\n  x\n}\nhtml {\n  y\n}\n"));
    }

    [Theory]
    [InlineData(":root {\n  color: red;\n}\n", "2:3 property must be a custom property")]
    [InlineData(":root {\n  color-scheme: dark;\n}\n", "2:3 property must be a custom property")]
    [InlineData(":root {\n  -webkit-x: 1;\n}\n", "2:3 property must be a custom property")]
    [InlineData(":root {\n  @import 'x.css';\n}\n", "2:3 property must be a custom property")]
    [InlineData(":root {\n  garbage\n}\n", "2:3 property must be a custom property")]
    [InlineData(":root {\n  --1a: x;\n}\n", "2:5 property must be a custom property")]
    [InlineData(":root {\n  --: x;\n}\n", "2:5 property must be a custom property")]
    [InlineData(":root {\n  --a.b: x;\n}\n", "2:6 property must be a custom property")]
    [InlineData(":root {\n  --a b: x;\n}\n", "2:7 property must be a custom property")]
    [InlineData(":root {\n  .a {\n    --b: 1;\n  }\n  --c: 2;\n}\n", "2:3 selector is not allowed")]
    [InlineData(":root {\n  @media (x) {\n  }\n}\n", "2:3 selector is not allowed")]
    [InlineData(":root {\n  a:hover {\n  }\n}\n", "2:3 selector is not allowed")]
    [InlineData(":root {\n  --a: 1;\n} x\n", "3:3 selector is not allowed")]
    [InlineData(":root {\n}\n}\n", "3:1 unexpected closing brace")]
    public void Block_lines_other_than_custom_properties_are_refused(string css, string expected) =>
        Assert.Equal([expected], Errors(css));

    [Theory]
    [InlineData("1", "2:9 expected one declaration ending in ';'")]
    [InlineData("1 ", "2:9 expected one declaration ending in ';'")]
    [InlineData("1; --b: 2;", "2:9 expected one declaration ending in ';'")]
    [InlineData("1; /* c */", "2:9 expected one declaration ending in ';'")]
    [InlineData("1, 2; ;", "2:12 expected one declaration ending in ';'")]
    public void Declarations_must_be_one_per_line_and_end_in_a_semicolon(string value, string expected) =>
        Assert.Equal([expected], Errors(Decl(value)));

    [Fact]
    public void Missing_name_value_or_colon_is_a_declaration_error()
    {
        Assert.Equal(["2:7 expected one declaration ending in ';'"], Errors(":root {\n  --a:\n}\n"));
        Assert.Equal(["2:6 expected one declaration ending in ';'"], Errors(":root {\n  --a\n}\n"));
        Assert.Equal(["2:6 expected one declaration ending in ';'"], Errors(":root {\n  --a;\n}\n"));
    }

    [Theory]
    // Functions outside the allow-list, any case and also inside quotes.
    [InlineData("url(https://example.test/x.png);", "2:8 value is not allowed")]
    [InlineData("URL(x);", "2:8 value is not allowed")]
    [InlineData("expression(alert(1));", "2:8 value is not allowed")]
    [InlineData("image-set(x 1x);", "2:8 value is not allowed")]
    [InlineData("var(--a) env(x);", "2:17 value is not allowed")]
    [InlineData("\"url(x)\";", "2:9 value is not allowed")]
    [InlineData("1px(2);", "2:8 value is not allowed")]
    [InlineData("(1px);", "2:8 value is not allowed")]
    // Characters outside the conservative set.
    [InlineData("\\31 23;", "2:8 value is not allowed")]
    [InlineData("\"x\\y\";", "2:10 value is not allowed")]
    [InlineData("red !important;", "2:12 value is not allowed")]
    [InlineData("@import;", "2:8 value is not allowed")]
    [InlineData("a<b;", "2:9 value is not allowed")]
    [InlineData("a>b;", "2:9 value is not allowed")]
    [InlineData("{x};", "2:8 value is not allowed")]
    [InlineData("x}x;", "2:9 value is not allowed")]
    [InlineData("a:b;", "2:9 value is not allowed")]
    [InlineData("1 * 2;", "2:10 value is not allowed")]
    [InlineData("1/*x;", "2:10 value is not allowed")]
    [InlineData("\"a{b}\";", "2:10 value is not allowed")]
    [InlineData("\"a@b\";", "2:10 value is not allowed")]
    [InlineData("\"a:b\";", "2:10 value is not allowed")]
    [InlineData("\"a<b\";", "2:10 value is not allowed")]
    [InlineData("\"x;y\";", "2:10 value is not allowed")]
    [InlineData("\"abc;", "2:12 value is not allowed")]
    [InlineData("\u00e9;", "2:8 value is not allowed")]
    [InlineData("1\u0001;", "2:9 value is not allowed")]
    [InlineData("1\r2;", "2:9 value is not allowed")]
    [InlineData("1\u007f;", "2:9 value is not allowed")]
    [InlineData("1\u0000;", "2:9 value is not allowed")]
    // Empty and unbalanced.
    [InlineData(";", "2:8 value is not allowed")]
    [InlineData("  ;", "2:10 value is not allowed")]
    [InlineData("\"abc", "2:8 value is not allowed")]
    [InlineData("'abc\";", "2:13 value is not allowed")]
    [InlineData("rgb(1 2 3;", "2:11 value is not allowed")]
    [InlineData("rgb(1 2 3));", "2:18 value is not allowed")]
    [InlineData("calc((1 + 2);", "2:12 value is not allowed")]
    [InlineData(");", "2:8 value is not allowed")]
    public void Unsafe_or_malformed_values_are_refused_at_the_first_offending_column(string value, string expected) =>
        Assert.Equal([expected], Errors(Decl(value)));

    [Theory]
    [InlineData("url(https://evil.test/x)")]
    [InlineData("@import 'https://evil.test/x.css'")]
    [InlineData("expression(alert(1))")]
    [InlineData("\\75rl(x)")]
    [InlineData("red; } body { background: red")]
    [InlineData("red} body{color:red")]
    [InlineData("red;}")]
    [InlineData("\"</style><script>\"")]
    [InlineData("\"a\\\"; } body { x: y\"")]
    [InlineData("image-set(\"x.png\" 1x)")]
    [InlineData("-moz-binding(x)")]
    [InlineData("var(--a)\\;")]
    public void Injection_attempts_never_pass_in_any_position(string payload)
    {
        // As a value, with and without the closing semicolon, and inside a quoted string.
        foreach (var css in new[] { Decl(payload + ";"), Decl(payload), Decl("\"" + payload + "\";"), Decl("calc(" + payload + ");") })
            Assert.NotEmpty(Errors(css));
        Assert.NotEmpty(Errors(payload + "\n"));
    }

    [Fact]
    public void An_unclosed_block_is_reported_once_at_its_opening()
    {
        Assert.Equal(["1:1 block is not closed"], Errors(":root {\n  --a: 1;\n"));
        Assert.Equal(["3:3 block is not closed"], Errors("/* x */\n\n  :root {\n  --a: 1;\n  --b: 2;\n"));
        Assert.Equal(["4:1 block is not closed"], Errors(":root {\n}\n\n[data-theme=\"dark\"] {\n  --a: 1;"));
        Assert.Equal(["1:1 block is not closed"], Errors(":root {"));
    }

    [Fact]
    public void An_unclosed_comment_is_reported_once_at_its_opening_and_swallows_the_rest()
    {
        Assert.Equal(["1:1 comment is not closed"], Errors("/* never\n:root {\n  --a: 1;\n}\n"));
        Assert.Equal(["3:3 comment is not closed"], Errors(":root {\n}\n  /* never\n  closed\n"));
        Assert.Equal(["2:3 comment is not closed"], Errors(":root {\n  /* x\n  --a: 1;\n}\n"));
        Assert.Equal(["1:1 comment is not closed"], Errors("/*"));
    }

    [Fact]
    public void Comments_are_standalone_with_no_trailing_code_nesting_or_inline_use()
    {
        Assert.Equal(["1:9 selector is not allowed"], Errors("/* x */ :root {\n}\n"));
        Assert.Equal(["2:11 expected one declaration ending in ';'"], Errors(":root {\n  /* x */ --a: 1;\n}\n"));
        Assert.Equal(["2:8 selector is not allowed"], Errors("/* a\n  b */ x\n"));
        Assert.Equal(["1:9 selector is not allowed"], Errors(":root { /* x */\n}\n"));
        Assert.Equal(["2:9 expected one declaration ending in ';'"], Errors(":root {\n  --a: 1; /* c */\n}\n"));
        Assert.Equal(["2:11 value is not allowed"], Errors(":root {\n  --a: 1 /* c */;\n}\n"));
        Assert.Equal(["1:6 comment is not closed"], Errors("/* a /* b */\n"));
        Assert.Equal(["2:5 comment is not closed"], Errors("/* a\n  b /* c\n*/\n"));
        Assert.Equal(["3:1 comment is not closed"], Errors(":root {\n}\n/* never"));
    }

    [Fact]
    public void Line_numbers_survive_multi_line_comments_and_blank_lines()
    {
        var css = "/* a\n b\n c */\n\n:root {\n/* d\n e */\n  --a: 1;\n  color: red;\n}\n";
        Assert.Equal(["9:3 property must be a custom property"], Errors(css));
    }

    [Fact]
    public void Several_independent_errors_are_all_reported_without_cascading()
    {
        var css = ":root {\n  color: red;\n  --a: 1\n  --b: url(x);\n  --c: 2;\n}\nbody {\n}\n}\n";
        Assert.Equal(["2:3 property must be a custom property", "3:9 expected one declaration ending in ';'", "4:8 value is not allowed",
            "7:1 selector is not allowed", "9:1 unexpected closing brace"], Errors(css));
    }

    [Fact]
    public void Diagnostics_use_the_stylesheet_file_and_arrive_in_file_order()
    {
        var d = ThemeCss.Validate("themes/x/theme.css", "body {\n}\n}\n");
        Assert.Equal([("themes/x/theme.css", 1, 1), ("themes/x/theme.css", 3, 1)], d.Select(x => (x.File, x.Line, x.Col)));
        Assert.All(d, x => Assert.Equal("themes/x/theme.css:" + x.Line + ":" + x.Col + ": error KARU608: " + x.Message, x.ToString()));
    }

    [Fact]
    public void Arbitrary_text_never_throws_and_every_error_is_positioned()
    {
        var rng = new Random(608);
        const string alphabet = ":root{}[]-\"'\\;()/*@ \t\r\n#%.,a1x!<>=\u00e9\u0001\uFEFF";
        for (var i = 0; i < 2000; i++)
        {
            var text = new string(Enumerable.Range(0, rng.Next(0, 60)).Select(_ => alphabet[rng.Next(alphabet.Length)]).ToArray());
            var lineCount = text.Split('\n').Length;
            foreach (var d in ThemeCss.Validate(File, text))
            {
                Assert.InRange(d.Line, 1, lineCount);
                Assert.True(d.Col >= 1, text);
                Assert.Equal(Codes.ThemeCssLine, d.Code);
            }
        }
    }

    [Fact]
    public void A_clean_result_means_every_non_comment_line_matches_the_grammar()
    {
        // Whatever the generator produces, an accepted file has no unsafe character outside comments.
        var rng = new Random(609);
        string[] pieces = [":root {", "}", "[data-theme=\"dark\"] {", "  --a: 1;", "  --b: #fff;", "  --c: var(--a);", "/* c */", "", "  color: red;", "  --d: url(x);"];
        for (var i = 0; i < 500; i++)
        {
            var text = string.Join('\n', Enumerable.Range(0, rng.Next(1, 8)).Select(_ => pieces[rng.Next(pieces.Length)]));
            if (ThemeCss.Validate(File, text).Count > 0) continue;
            Assert.DoesNotContain("url(", text);
            Assert.DoesNotContain("color: red", text);
        }
    }
}
