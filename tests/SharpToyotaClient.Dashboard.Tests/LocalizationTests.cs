using SharpToyotaClient.Dashboard.Localization;

namespace SharpToyotaClient.Dashboard.Tests;

public sealed class LocalizationTests
{
    [Theory]
    [InlineData("nl", "Overzicht")]
    [InlineData("de", "Übersicht")]
    [InlineData("fr", "Aperçu")]
    [InlineData("es", "Resumen")]
    public void Shipped_catalogs_translate_the_primary_navigation(string culture, string expected)
    {
        var localizer = new DashboardLocalizer(culture);

        Assert.Equal(expected, localizer["nav.overview"]);
        Assert.Equal(culture, localizer.Culture);
    }

    [Theory]
    [InlineData("nl-NL", "nl")]
    [InlineData("de-DE", "de")]
    [InlineData("fr-FR", "fr")]
    [InlineData("es-ES", "es")]
    [InlineData("pt-BR", "en")]
    [InlineData("", "en")]
    public void Browser_cultures_are_normalized_to_a_supported_language(string input, string expected)
    {
        Assert.Equal(expected, DashboardLocalizer.Normalize(input));
    }

    [Fact]
    public void Unsupported_language_falls_back_to_english()
    {
        Assert.Equal("Overview", new DashboardLocalizer("pt-BR")["nav.overview"]);
        Assert.Equal("missing.key", new DashboardLocalizer("nl")["missing.key"]);
    }

    [Fact]
    public void Format_uses_the_message_placeholders()
    {
        var german = new DashboardLocalizer("de");

        Assert.Equal("Dashboard 1.3.1", german.Format("app.version", "1.3.1"));
    }

    [Fact]
    public void Durations_and_ages_use_the_selected_language()
    {
        var dutch = new DashboardLocalizer("nl");
        var now = DateTimeOffset.UtcNow;

        Assert.Equal("1 u 15 m", dutch.FormatDuration(75));
        Assert.Equal("3 min geleden", dutch.FormatAge(now.AddMinutes(-3), now));
        Assert.Equal("Nooit", dutch.FormatAge(null, now));
    }

    [Fact]
    public void Known_sync_diagnostics_are_localized()
    {
        var dutch = new DashboardLocalizer("nl");

        Assert.Equal(
            "Toyota-inloggegevens zijn niet geconfigureerd. Sla ze op in Instellingen of stel TOYOTA_USERNAME/TOYOTA_PASSWORD in.",
            SyncMessageText.Localize(dutch, "Toyota credentials are not configured. Save them in Settings or set TOYOTA_USERNAME/TOYOTA_PASSWORD."));
        Assert.Equal("provider detail", SyncMessageText.Localize(dutch, "provider detail"));
    }

    [Fact]
    public void Sync_finished_uses_correct_dutch_plural_forms()
    {
        var dutch = new DashboardLocalizer("nl");

        Assert.Equal(
            "Synchronisatie voltooid: 1 momentopname, 1 reis.",
            SyncMessageText.FormatFinished(dutch, 1, 1));
        Assert.Equal(
            "Synchronisatie voltooid: 3 momentopnamen, 2 reizen.",
            SyncMessageText.FormatFinished(dutch, 3, 2));
        Assert.Equal(
            "Synchronisatie voltooid: 0 momentopnamen, 0 reizen.",
            SyncMessageText.FormatFinished(dutch, 0, 0));
        Assert.DoesNotContain("reis(en)", SyncMessageText.FormatFinished(dutch, 2, 2), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_supported_language_has_a_catalog_and_onboarding_strings()
    {
        foreach (var culture in DashboardLocalizer.Cultures)
        {
            var localizer = new DashboardLocalizer(culture.Code);
            Assert.Equal(culture.NativeName, localizer.NativeName);
            Assert.NotEqual("nav.overview", localizer["nav.overview"]);
            Assert.NotEqual("toyotaLogin.heading", localizer["toyotaLogin.heading"]);
            Assert.NotEqual("toyotaLogin.submit", localizer["toyotaLogin.submit"]);
            Assert.NotEqual("toyotaLogin.syncing", localizer["toyotaLogin.syncing"]);
            Assert.NotEqual("home.syncFinishedCounted", localizer["home.syncFinishedCounted"]);
        }
    }
}
