using System.Globalization;
using Microsoft.AspNetCore.Localization;

namespace SharpToyotaClient.Dashboard.Localization;

/// <summary>Registers the dashboard localizer and browser/cookie culture selection.</summary>
public static class LocalizationSetup
{
    /// <summary>Adds the portable-object localizer and request localization.</summary>
    public static IServiceCollection AddDashboardLocalization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddLocalization();
        services.AddScoped<DashboardLocalizer>(_ => new DashboardLocalizer(CultureInfo.CurrentUICulture.Name));

        services.Configure<RequestLocalizationOptions>(options =>
        {
            var cultures = DashboardLocalizer.Cultures
                .Select(option => new CultureInfo(option.Code))
                .ToList();

            options.DefaultRequestCulture = new RequestCulture(DashboardLocalizer.DefaultCulture);
            options.SupportedCultures = cultures;
            options.SupportedUICultures = cultures;
            options.FallBackToParentCultures = true;
            options.FallBackToParentUICultures = true;
            options.RequestCultureProviders =
            [
                new CookieRequestCultureProvider { CookieName = UiPreferences.CultureCookie },
                new AcceptLanguageHeaderRequestCultureProvider(),
            ];
        });

        return services;
    }
}
