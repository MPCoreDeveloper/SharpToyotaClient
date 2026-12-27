namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Reads the Home Assistant add-on options file, including the newer service interval.</summary>
public sealed class AddOnOptionsTests
{
    [Fact]
    public void Reads_the_options_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"options-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "toyota_username": "user@example.com",
              "service_interval_km": 20000,
              "snapshot_retention_days": 365
            }
            """);

        try
        {
            var options = AddOnOptions.Load(path);

            Assert.Equal("user@example.com", options.ToyotaUsername);
            Assert.Equal(20_000, options.ServiceIntervalKm);
            Assert.Equal(365, options.SnapshotRetentionDays);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Missing_file_yields_no_overrides()
    {
        var options = AddOnOptions.Load(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json"));

        Assert.Null(options.ServiceIntervalKm);
        Assert.Null(options.ToyotaUsername);
    }
}
