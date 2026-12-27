using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>Encrypts, stores and reads secret values in the dashboard database.</summary>
public sealed class SecretStore(DashboardDatabase database, SecretRepository repository)
{
    /// <summary>Stores a plaintext secret after AES-GCM protection.</summary>
    public async Task SetAsync(string key, string plaintext, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var protectedValue = await database.ProtectSecretAsync(plaintext, cancellationToken).ConfigureAwait(false);
        await repository.SetAsync(key, protectedValue, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads and decrypts a secret, or returns <see langword="null"/> when absent.</summary>
    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var protectedValue = await repository.GetAsync(key, cancellationToken).ConfigureAwait(false);
        return await database.UnprotectSecretAsync(protectedValue, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes a secret.</summary>
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        repository.RemoveAsync(key, cancellationToken);
}
