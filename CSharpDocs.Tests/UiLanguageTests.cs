using CSharpDocs.Data;
using CSharpDocs.Web;
using System.Text.Json;

namespace CSharpDocs.Tests;

public class UiLanguageTests
{
    [Fact]
    public void Translation_Keys_Are_Consistent_Across_Languages()
    {
        var assembly = typeof(UiLanguage).Assembly;
        var name = assembly.GetManifestResourceNames()
            .Single(item => item.EndsWith("Web.Static.locales.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var document = JsonDocument.Parse(stream);
        var languages = document.RootElement;
        var expected = languages.GetProperty("ru").EnumerateObject()
            .Select(property => property.Name).Order().ToArray();

        foreach (var language in new[] { "en", "es" })
        {
            var actual = languages.GetProperty(language).EnumerateObject()
                .Select(property => property.Name).Order().ToArray();
            Assert.Equal(expected, actual);
        }

        Assert.All(expected, key => Assert.Matches("^[a-z][a-z0-9_]*$", key));
    }

    [Theory]
    [InlineData("ru", "Сборка")]
    [InlineData("en", "Assembly")]
    [InlineData("es", "Ensamblado")]
    public async Task Renders_Application_Text_In_Requested_Language(string language, string expected)
    {
        await UiLanguage.UseAsync(language, () =>
        {
            var html = Pages.HomePage(new ApiModel(), commentsEnabled: false);
            Assert.Contains(expected, html);
            Assert.DoesNotContain(UiLanguage.Translate("all_comments"), html);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Languages_Are_Isolated_Between_Concurrent_Requests()
    {
        async Task<string> Render(string language)
        {
            var result = "";
            await UiLanguage.UseAsync(language, async () =>
            {
                await Task.Yield();
                result = UiLanguage.Translate("assembly");
            });
            return result;
        }

        var translations = await Task.WhenAll(Render("en"), Render("es"));
        Assert.Equal(["Assembly", "Ensamblado"], translations);
        Assert.Equal("en", UiLanguage.Current);
    }

    [Fact]
    public void Unsupported_Default_Language_Is_Rejected()
    {
        var exception = Assert.Throws<ArgumentException>(() => Options.FromArgs(["-language", "fr"]));
        Assert.Contains("Unsupported UI language", exception.Message);
    }

    [Theory]
    [InlineData("ru", "Загружено типов: {0}")]
    [InlineData("en", "Loaded types: {0}")]
    [InlineData("es", "Tipos cargados: {0}")]
    public void Startup_Messages_Use_Configured_Language(string language, string expected)
    {
        Assert.Equal(expected, UiLanguage.Translate("loaded_types", language));
    }
}
