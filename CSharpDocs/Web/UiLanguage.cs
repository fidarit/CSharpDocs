using System.Text.Json;

namespace CSharpDocs.Web;

/// <summary>Application UI translations. API documentation and comments are not translated.</summary>
public static class UiLanguage
{
    private static readonly AsyncLocal<string?> CurrentLanguage = new();
    private static readonly JsonDocument Translations = LoadTranslations();

    public static string Current => CurrentLanguage.Value ?? "en";

    public static string CurrentMessages => Translations.RootElement.GetProperty(Current).GetRawText();

    public static bool IsSupported(string? language) => language is "ru" or "en" or "es";

    public static string Translate(string key, string? language = null)
    {
        var selectedLanguage = language ?? Current;
        if (Translations.RootElement.TryGetProperty(selectedLanguage, out var translations) &&
            translations.TryGetProperty(key, out var value))
            return value.GetString() ?? key;

        return key;
    }

    internal static async Task UseAsync(string language, Func<Task> next)
    {
        var previous = CurrentLanguage.Value;
        CurrentLanguage.Value = language;
        try
        {
            await next();
        }
        finally
        {
            CurrentLanguage.Value = previous;
        }
    }

    private static JsonDocument LoadTranslations()
    {
        var assembly = typeof(UiLanguage).Assembly;
        var resource = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith("Web.Static.locales.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("UI translations are missing.");
        return JsonDocument.Parse(stream);
    }
}
