namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>Merges several sources (keyless OSM plus Open Charge Map) into one candidate list.</summary>
/// <param name="sources">Configured sources; unconfigured ones are skipped.</param>
/// <param name="logger">Optional logger for a source that fails.</param>
public sealed class CompositeChargePointSource(
    IEnumerable<IChargePointSource> sources,
    ILogger<CompositeChargePointSource>? logger = null) : IChargePointSource
{
    private readonly IReadOnlyList<IChargePointSource> _sources = sources.ToList();

    /// <inheritdoc />
    public string Name => "composite";

    /// <inheritdoc />
    public bool IsConfigured => _sources.Any(source => source.IsConfigured);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChargePoint>> FindAlongAsync(
        RoutePath path,
        double corridorKm,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ChargePoint>();
        foreach (var source in _sources.Where(source => source.IsConfigured))
        {
            try
            {
                results.AddRange(await source
                    .FindAlongAsync(path, corridorKm, cancellationToken)
                    .ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One source failing must not break the plan: the other one still contributes.
                logger?.LogWarning(ex, "Charging station source {Source} failed", source.Name);
            }
        }

        return results;
    }
}
