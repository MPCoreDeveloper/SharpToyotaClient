using Microsoft.Extensions.Hosting;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Minimal <see cref="IHostEnvironment"/> for credential-source tests.</summary>
internal sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = environmentName;
    public string ApplicationName { get; set; } = "tests";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
        new Microsoft.Extensions.FileProviders.NullFileProvider();
}

/// <summary>Credential precedence, encrypted storage and the master-key resolver.</summary>
public sealed class CredentialStoreTests : IDisposable
{
    private readonly List<string> _temporaryDirectories = [];

    public void Dispose()
    {
        foreach (var directory in _temporaryDirectories)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best effort.
            }
        }

        Environment.SetEnvironmentVariable("TOYOTA_USERNAME", null);
        Environment.SetEnvironmentVariable("TOYOTA_PASSWORD", null);
        Environment.SetEnvironmentVariable("TOYOTA_CREDENTIALS_DIR", null);
    }

    [Fact]
    public async Task Saved_credentials_win_over_environment_and_round_trip_through_the_database()
    {
        await using var db = new TestDatabase();
        Environment.SetEnvironmentVariable("TOYOTA_USERNAME", "env@example.com");
        Environment.SetEnvironmentVariable("TOYOTA_PASSWORD", "env-password");

        var store = db.CreateCredentialStore();
        await store.SaveToyotaCredentialsAsync("saved@example.com", "saved-password");

        var effective = await store.GetToyotaCredentialsAsync();

        Assert.NotNull(effective);
        Assert.Equal("saved@example.com", effective!.Username);
        Assert.Equal("saved-password", effective.Password);
        Assert.Equal(CredentialSource.Dashboard, effective.Source);

        // The password is stored AES-GCM protected, never as plaintext.
        var raw = await db.Secrets.GetAsync(CredentialStore.PasswordSecretKey);
        Assert.NotNull(raw);
        Assert.DoesNotContain("saved-password", raw, StringComparison.Ordinal);
        Assert.Equal("saved-password", await db.SecretStore.GetAsync(CredentialStore.PasswordSecretKey));
    }

    [Fact]
    public async Task Environment_is_used_when_nothing_is_saved_and_removing_the_saved_pair_falls_back()
    {
        await using var db = new TestDatabase();
        Environment.SetEnvironmentVariable("TOYOTA_USERNAME", "env@example.com");
        Environment.SetEnvironmentVariable("TOYOTA_PASSWORD", "env-password");

        var store = db.CreateCredentialStore();
        await store.SaveToyotaCredentialsAsync("saved@example.com", "saved-password");
        Assert.Equal(CredentialSource.Dashboard, (await store.GetToyotaCredentialsAsync())!.Source);

        await store.ClearToyotaCredentialsAsync();

        var effective = await store.GetToyotaCredentialsAsync();
        Assert.NotNull(effective);
        Assert.Equal(CredentialSource.Environment, effective!.Source);
        Assert.Equal("env@example.com", effective.Username);
    }

    [Fact]
    public async Task Development_folder_is_only_used_outside_production()
    {
        await using var db = new TestDatabase();
        var folder = CreateTempDirectory();
        File.WriteAllText(Path.Combine(folder, "ToyotaClientUsername.txt"), "dev@example.com\n");
        File.WriteAllText(Path.Combine(folder, "ToyotaClientPassword.txt"), "dev-password\n");
        Environment.SetEnvironmentVariable("TOYOTA_CREDENTIALS_DIR", folder);

        var development = db.CreateCredentialStore("Development");
        var fromFolder = await development.GetToyotaCredentialsAsync();

        Assert.NotNull(fromFolder);
        Assert.Equal(CredentialSource.DevelopmentFolder, fromFolder!.Source);
        Assert.Equal("dev@example.com", fromFolder.Username);
        Assert.Equal("dev-password", fromFolder.Password);

        var production = db.CreateCredentialStore("Production");
        Assert.Null(await production.GetToyotaCredentialsAsync());
    }

    [Fact]
    public async Task Secret_repository_lists_keys_and_removes_values()
    {
        await using var db = new TestDatabase();

        await db.SecretStore.SetAsync("a", "one");
        await db.SecretStore.SetAsync("b", "two");

        var keys = await db.Secrets.KeysAsync();
        Assert.Contains("a", keys);
        Assert.Contains("b", keys);

        await db.SecretStore.RemoveAsync("a");
        Assert.Null(await db.SecretStore.GetAsync("a"));
        Assert.Equal("two", await db.SecretStore.GetAsync("b"));
    }

    private string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "toyota-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        _temporaryDirectories.Add(directory);
        return directory;
    }
}
