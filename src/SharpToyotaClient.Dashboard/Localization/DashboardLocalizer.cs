using System.Globalization;
using System.Reflection;
using System.Text;

namespace SharpToyotaClient.Dashboard.Localization;

/// <summary>A supported UI language.</summary>
public sealed record CultureOption(string Code, string NativeName);

/// <summary>
/// Small, dependency-free Portable Object (gettext <c>.po</c>) localizer for the dashboard UI.
/// </summary>
/// <remarks>
/// Catalogs are embedded in the assembly, so the same code works in Docker, tests and the Home
/// Assistant app without copying content files. English is always the fallback catalog.
/// </remarks>
public sealed class DashboardLocalizer
{
    /// <summary>The fallback language.</summary>
    public const string DefaultCulture = "en";

    /// <summary>All languages shipped with the dashboard.</summary>
    public static IReadOnlyList<CultureOption> Cultures { get; } =
    [
        new("en", "English"),
        new("nl", "Nederlands"),
        new("de", "Deutsch"),
        new("fr", "Français"),
        new("es", "Español"),
    ];

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Catalogs =
        LoadCatalogs();

    private readonly IReadOnlyDictionary<string, string> _messages;

    /// <summary>Creates a localizer for the current UI culture.</summary>
    public DashboardLocalizer()
        : this(CultureInfo.CurrentUICulture.Name)
    {
    }

    /// <summary>Creates a localizer for a specific culture.</summary>
    public DashboardLocalizer(string? culture)
    {
        Culture = Normalize(culture);
        _messages = Catalogs.TryGetValue(Culture, out var catalog) ? catalog : EmptyCatalog;
    }

    /// <summary>The normalized two-letter language code.</summary>
    public string Culture { get; }

    /// <summary>Gets a translated message.</summary>
    public string this[string key] => Get(key);

    /// <summary>Gets a translated message, falling back to English and then the key.</summary>
    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (_messages.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        if (Catalogs.TryGetValue(DefaultCulture, out var english)
            && english.TryGetValue(key, out value)
            && !string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        return key;
    }

    /// <summary>Gets a translated message and applies <see cref="string.Format(IFormatProvider,string,object[])"/>.</summary>
    public string Format(string key, params object?[] arguments)
    {
        var template = Get(key);
        if (arguments.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, arguments);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>Normalizes a browser or user culture to a supported language.</summary>
    public static string Normalize(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return DefaultCulture;
        }

        var language = culture.Trim().Split('-', '_')[0].ToLowerInvariant();
        return Cultures.Any(option => option.Code == language) ? language : DefaultCulture;
    }

    /// <summary>The native name of the current language.</summary>
    public string NativeName => Cultures.First(option => option.Code == Culture).NativeName;

    /// <summary>Formats a duration with localized minute/hour labels.</summary>
    public string FormatDuration(int minutes) => minutes < 0
        ? this["common.notAvailable"]
        : minutes < 60
            ? Format("duration.minutes", minutes)
            : Format("duration.hoursMinutes", minutes / 60, minutes % 60);

    /// <summary>Formats a relative age with localized labels.</summary>
    public string FormatAge(DateTimeOffset? moment, DateTimeOffset now)
    {
        if (moment is null)
        {
            return this["common.never"];
        }

        var delta = now - moment.Value;
        if (delta < TimeSpan.Zero)
        {
            delta = TimeSpan.Zero;
        }

        if (delta.TotalMinutes < 1)
        {
            return this["age.justNow"];
        }

        if (delta.TotalMinutes < 60)
        {
            return Format("age.minutesAgo", (int)delta.TotalMinutes);
        }

        if (delta.TotalHours < 24)
        {
            return Format("age.hoursAgo", (int)delta.TotalHours);
        }

        return Format("age.daysAgo", (int)delta.TotalDays);
    }


    private static readonly IReadOnlyDictionary<string, string> EmptyCatalog =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> LoadCatalogs()
    {
        var assembly = typeof(DashboardLocalizer).Assembly;
        var catalogs = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var suffix = resource.EndsWith(".po", StringComparison.OrdinalIgnoreCase)
                ? resource[..^3].Split('.').LastOrDefault()
                : null;
            if (suffix is null || !Cultures.Any(option => option.Code == suffix))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream is null)
            {
                continue;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8);
            catalogs[suffix] = ParsePo(reader.ReadToEnd());
        }

        return catalogs;
    }

    /// <summary>Parses the subset of gettext PO used by the shipped catalogs.</summary>
    private static IReadOnlyDictionary<string, string> ParsePo(string content)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string? id = null;
        StringBuilder? value = null;

        void Flush()
        {
            if (id is not null && value is not null && id.Length > 0)
            {
                result[id] = value.ToString();
            }

            id = null;
            value = null;
        }

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                Flush();
                continue;
            }

            if (line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("msgid ", StringComparison.Ordinal))
            {
                Flush();
                id = Unquote(line[6..]);
                value = new StringBuilder();
            }
            else if (line.StartsWith("msgstr ", StringComparison.Ordinal))
            {
                if (id is null)
                {
                    continue;
                }

                value ??= new StringBuilder();
                value.Append(Unquote(line[7..]));
            }
            else if (line.StartsWith('"') && id is not null)
            {
                value ??= new StringBuilder();
                value.Append(Unquote(line));
            }
        }

        Flush();
        return result;
    }

    private static string Unquote(string value)
    {
        var text = value.Trim();
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            text = text[1..^1];
        }

        var builder = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] != '\\' || index + 1 >= text.Length)
            {
                builder.Append(text[index]);
                continue;
            }

            var escaped = text[++index];
            builder.Append(escaped switch
            {
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                '"' => '"',
                '\\' => '\\',
                _ => escaped,
            });
        }

        return builder.ToString();
    }
}
