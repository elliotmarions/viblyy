using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// The language Claude Desktop shows itself in. <see cref="ClaudeDesktopWatcher"/> finds
/// Claude's buttons by their English names ("Stop response", "Send message", "Stop",
/// "Send"), so in any other language the chat and the Code tab's cloud sessions are never
/// followed, and nothing said why. Found in the launch review, 2026-09-27. Until the labels
/// are data per language, Viblyy says so instead: in the window, in the setup, and once in
/// a notification.
///
/// Claude Desktop keeps the choice as <c>locale</c> in <c>%APPDATA%\Claude\config.json</c>,
/// written when the language is changed. Without one it takes the first of Windows'
/// preferred languages it has a translation for, by the whole tag and then by the language
/// alone, and English when none fits. Read from Claude Desktop 2.9939's own code on
/// 2026-09-27, and done the same here, so a Claude on a German Windows that was never set
/// is German here too.
///
/// Only the one key is looked at. The rest of config.json, the sign-in among it, is passed
/// over by the reader without being turned into anything.
/// </summary>
public static class ClaudeLanguage
{
    /// <summary>The translations Claude Desktop 2.9939 ships, the <c>*.json</c> next to its exe.</summary>
    public static readonly string[] Catalogs =
        ["de-DE", "en-US", "es-419", "es-ES", "fr-FR", "hi-IN", "id-ID", "it-IT", "ja-JP", "ko-KR", "pt-BR"];

    private const string DismissedValue = "ClaudeLanguageDismissed";

    public static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "config.json");

    /// <summary>Claude Desktop's language now, or null where it has never run for this user.</summary>
    public static string? Read()
    {
        byte[] json;
        try
        {
            if (!File.Exists(ConfigPath)) return null;
            using var file = new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            json = new byte[file.Length];
            file.ReadExactly(json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return Effective(LocaleIn(json), PreferredLanguages());
    }

    /// <summary>The top-level <c>locale</c> of config.json, or null when there is none.</summary>
    public static string? LocaleIn(ReadOnlySpan<byte> json)
    {
        if (json.StartsWith("﻿"u8)) json = json[3..];
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isLocale = reader.ValueTextEquals("locale"u8);
                if (!reader.Read()) return null;
                if (isLocale) return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                reader.Skip();
            }
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>
    /// The language Claude Desktop picks: the one chosen if it has it, else the first of
    /// Windows' languages it has, by the whole tag and then by the language alone
    /// (<c>de-AT</c> is <c>de-DE</c>), else English.
    /// </summary>
    public static string Effective(string? chosen, IEnumerable<string> preferred)
    {
        if (chosen is not null && Catalogs.Contains(chosen)) return chosen;
        foreach (var language in preferred)
        {
            if (Catalogs.Contains(language)) return language;
            var prefix = language.Split('-')[0] + "-";
            if (Catalogs.FirstOrDefault(c => c.StartsWith(prefix, StringComparison.Ordinal)) is { } near) return near;
        }
        return "en-US";
    }

    public static bool IsEnglish(string locale) =>
        locale == "en" || locale.StartsWith("en-", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The languages of <see cref="Catalogs"/> by their English names. Written out, because
    /// the app is built with invariant globalization (Directory.Build.props), where .NET
    /// knows no culture's name.
    /// </summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["de"] = "German", ["en"] = "English", ["es"] = "Spanish", ["fr"] = "French", ["hi"] = "Hindi",
        ["id"] = "Indonesian", ["it"] = "Italian", ["ja"] = "Japanese", ["ko"] = "Korean", ["pt"] = "Portuguese",
    };

    /// <summary>The language by its English name, "German" for <c>de-DE</c>, for the window to say; the tag itself for one Claude did not have.</summary>
    public static string Name(string locale) =>
        Names.TryGetValue(locale.Split('-')[0], out var name) ? name : locale;

    /// <summary>
    /// Windows' preferred languages, in order: Settings' language list, which is what
    /// Electron's <c>getPreferredSystemLanguages</c> reads. The display language if the list
    /// cannot be read.
    /// </summary>
    public static IReadOnlyList<string> PreferredLanguages()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
            if (key?.GetValue("Languages") is string[] { Length: > 0 } languages) return languages;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return [CultureInfo.CurrentUICulture.Name];
    }

    /// <summary>
    /// Whether the warning should show for this language. Hidden by hand, it stays hidden
    /// for that language only: someone who uses Claude Code in a terminal alone has no use
    /// for it, and a change of language is worth saying again.
    /// </summary>
    public static bool Warn(string? locale) => locale is not null && !IsEnglish(locale) && ReadDismissed() != locale;

    public static string? ReadDismissed()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Prefs.Key);
            return key?.GetValue(DismissedValue) as string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public static void Dismiss(string locale)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Prefs.Key);
            key.SetValue(DismissedValue, locale, RegistryValueKind.String);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
    }
}
