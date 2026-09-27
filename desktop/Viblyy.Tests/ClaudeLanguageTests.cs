using System.Text;

namespace Viblyy.Tests;

/// <summary>
/// Claude Desktop's language, worked out as Claude Desktop 2.9939 does it: the one chosen in
/// config.json, else Windows' languages, else English. The config files here are made up in
/// its shape; a real one holds a sign-in and is never a fixture.
/// </summary>
public class ClaudeLanguageTests
{
    private static string? LocaleIn(string json) => ClaudeLanguage.LocaleIn(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void The_locale_is_read_from_among_the_other_keys() =>
        Assert.Equal("de-DE", LocaleIn("""{"oauth:tokenCache":{"a":["made up",1]},"locale":"de-DE","userThemeMode":"dark"}"""));

    [Theory]
    [InlineData("""{"userThemeMode":"dark"}""")]
    [InlineData("""{"settings":{"locale":"de-DE"}}""")]
    [InlineData("""{"locale":null}""")]
    [InlineData("""[]""")]
    [InlineData("""not json""")]
    [InlineData("")]
    public void No_locale_of_its_own_is_none(string json) => Assert.Null(LocaleIn(json));

    [Fact]
    public void A_byte_order_mark_is_passed_over() =>
        Assert.Equal("fr-FR", ClaudeLanguage.LocaleIn([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("""{"locale":"fr-FR"}""")]));

    [Fact]
    public void The_language_chosen_in_Claude_wins() =>
        Assert.Equal("ja-JP", ClaudeLanguage.Effective("ja-JP", ["en-US"]));

    [Fact]
    public void A_choice_Claude_has_no_translation_for_falls_to_Windows() =>
        Assert.Equal("de-DE", ClaudeLanguage.Effective("xx-XX", ["de-DE"]));

    [Theory]
    [InlineData(new[] { "de-DE", "en-US" }, "de-DE")]
    [InlineData(new[] { "de-AT" }, "de-DE")]          // the language alone
    [InlineData(new[] { "es-MX" }, "es-419")]         // the first of Claude's with that language
    [InlineData(new[] { "sv-SE", "fr-CA" }, "fr-FR")] // Swedish has none, the next does
    [InlineData(new[] { "sv-SE" }, "en-US")]          // none at all: English
    [InlineData(new[] { "en-GB" }, "en-US")]
    [InlineData(new string[0], "en-US")]
    public void Never_chosen_it_follows_Windows_languages(string[] windows, string expected) =>
        Assert.Equal(expected, ClaudeLanguage.Effective(null, windows));

    [Theory]
    [InlineData("en-US", true)]
    [InlineData("en", true)]
    [InlineData("de-DE", false)]
    [InlineData("es-419", false)]
    public void Only_English_is_followed(string locale, bool english) =>
        Assert.Equal(english, ClaudeLanguage.IsEnglish(locale));

    [Theory]
    [InlineData("de-DE", "German")]
    [InlineData("es-419", "Spanish")]
    [InlineData("pt-BR", "Portuguese")]
    public void The_window_names_the_language(string locale, string name) =>
        Assert.Equal(name, ClaudeLanguage.Name(locale));

    [Fact]
    public void Every_language_Claude_has_is_named() =>
        Assert.All(ClaudeLanguage.Catalogs, c => Assert.NotEqual(c, ClaudeLanguage.Name(c)));

    [Fact]
    public void A_language_Claude_did_not_have_is_named_by_its_tag() => Assert.Equal("sv-SE", ClaudeLanguage.Name("sv-SE"));

    [Fact]
    public void Every_language_Claude_has_but_English_is_warned_about() =>
        Assert.Equal(new[] { "en-US" }, ClaudeLanguage.Catalogs.Where(ClaudeLanguage.IsEnglish));
}
