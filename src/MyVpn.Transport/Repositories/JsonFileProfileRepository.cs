using MyVpn.Core.Abstractions;
using MyVpn.Core.Models;
using MyVpn.Transport.Environment;
using MyVpn.Transport.Parsers;
using MyVpn.Transport.Security;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyVpn.Transport.Repositories;

public sealed class JsonFileProfileRepository : IProfileRepository, IConnectionProfileRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _profilesFilePath;
    private readonly string _activeProfileIdPath;

    public JsonFileProfileRepository()
    {
        AppPaths.EnsureCreated();
        Directory.CreateDirectory(AppPaths.ProfilesDir);

        _profilesFilePath = Path.Combine(AppPaths.ProfilesDir, "profiles.json");
        _activeProfileIdPath = Path.Combine(AppPaths.ProfilesDir, "active-profile-id.txt");
    }

    public async Task SaveAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
    {
        var profiles = await LoadAllInternalAsync(cancellationToken);
        var existingIndex = profiles.FindIndex(x => x.Id == profile.Id);

        if (existingIndex >= 0)
            profiles[existingIndex] = profile;
        else
            profiles.Add(profile);

        await SaveAllInternalAsync(profiles, cancellationToken);
        await SetActiveAsync(profile.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<ProxyProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var profiles = await LoadAllInternalAsync(cancellationToken);
        return profiles
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Address, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public Task<IReadOnlyList<ProxyProfile>> LoadProfilesAsync(CancellationToken cancellationToken = default)
        => GetAllAsync(cancellationToken);

    public Task SaveProfilesAsync(IReadOnlyList<ProxyProfile> profiles, CancellationToken cancellationToken = default)
        => SaveAllInternalAsync(profiles.ToList(), cancellationToken);

    public Task AddProfileAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
        => SaveAsync(profile, cancellationToken);

    public Task UpdateProfileAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
        => SaveAsync(profile, cancellationToken);

    public async Task SetFavoriteAsync(string profileId, bool isFavorite, CancellationToken cancellationToken = default)
    {
        var profiles = await LoadAllInternalAsync(cancellationToken);
        var profile = profiles.FirstOrDefault(x => x.Id == profileId);
        if (profile is null)
            return;

        profile.IsFavorite = isFavorite;
        profile.UpdatedAt = DateTimeOffset.Now;
        await SaveAllInternalAsync(profiles, cancellationToken);
    }

    public Task DeleteProfileAsync(string profileId, CancellationToken cancellationToken = default)
        => DeleteAsync(profileId, cancellationToken);

    public async Task<ProxyProfile?> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        var profiles = await LoadAllInternalAsync(cancellationToken);
        if (profiles.Count == 0)
            return null;

        var activeId = await ReadActiveProfileIdAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(activeId))
        {
            var active = profiles.FirstOrDefault(x => x.Id == activeId);
            if (active is not null)
                return active;
        }

        return profiles
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Address, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    public async Task SetActiveAsync(string profileId, CancellationToken cancellationToken = default)
    {
        var profiles = await LoadAllInternalAsync(cancellationToken);
        if (profiles.All(x => x.Id != profileId))
            return;

        await File.WriteAllTextAsync(_activeProfileIdPath, profileId, cancellationToken);
    }

    public async Task DeleteAsync(string profileId, CancellationToken cancellationToken = default)
    {
        var profiles = await LoadAllInternalAsync(cancellationToken);
        var removed = profiles.RemoveAll(x => x.Id == profileId) > 0;
        if (!removed)
            return;

        await SaveAllInternalAsync(profiles, cancellationToken);

        var activeId = await ReadActiveProfileIdAsync(cancellationToken);
        if (activeId == profileId)
        {
            if (profiles.Count == 0)
            {
                if (File.Exists(_activeProfileIdPath))
                    File.Delete(_activeProfileIdPath);
            }
            else
            {
                await SetActiveAsync(profiles[0].Id, cancellationToken);
            }
        }
    }

    private async Task<List<ProxyProfile>> LoadAllInternalAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_profilesFilePath))
            return [];

        try
        {
            List<ProxyProfile> profiles;
            await using (var stream = File.OpenRead(_profilesFilePath))
            {
                profiles = await JsonSerializer.DeserializeAsync<List<ProxyProfile>>(stream, JsonOptions, cancellationToken)
                    ?? [];
            }

            var decrypted = UnprotectStoredProfiles(profiles);
            if (RepairStoredProfiles(profiles))
                decrypted = true;

            if (decrypted)
                await SaveAllInternalAsync(profiles, cancellationToken);

            return profiles;
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to deserialize profiles: {ex.Message}");
            BackupCorruptProfileStore();
            return [];
        }
    }

    private void BackupCorruptProfileStore()
    {
        try
        {
            if (!File.Exists(_profilesFilePath))
                return;

            var backupPath = Path.Combine(
                Path.GetDirectoryName(_profilesFilePath)!,
                $"profiles.corrupt-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.json.bak");
            File.Copy(_profilesFilePath, backupPath, overwrite: false);
        }
        catch
        {
            // A backup is best-effort; imports should still be able to proceed with a fresh store.
        }
    }

    private static bool RepairStoredProfiles(List<ProxyProfile> profiles)
    {
        var changed = false;

        foreach (var profile in profiles)
        {
            if (profile.ProtocolType != ProtocolType.WireGuard || string.IsNullOrWhiteSpace(profile.RawConfig))
                continue;

            var profileChanged = false;
            profileChanged |= FillIfMissing(profile, nameof(profile.PrivateKey), Lines.Value(profile.RawConfig, "PrivateKey", "Interface"));
            profileChanged |= FillIfMissing(profile, nameof(profile.PublicKey), Lines.Value(profile.RawConfig, "PublicKey", "Peer"));
            profileChanged |= FillIfMissing(profile, nameof(profile.PresharedKey), Lines.Value(profile.RawConfig, "PresharedKey", "Peer"));
            profileChanged |= FillIfMissing(profile, nameof(profile.InterfaceAddress), Lines.Value(profile.RawConfig, "Address", "Interface"));
            profileChanged |= FillIfMissing(profile, nameof(profile.Dns), Lines.Value(profile.RawConfig, "DNS", "Interface"));
            profileChanged |= FillIfMissing(profile, nameof(profile.AllowedIPs), Lines.Value(profile.RawConfig, "AllowedIPs", "Peer"));

            if (profile.PersistentKeepalive <= 0 &&
                int.TryParse(Lines.Value(profile.RawConfig, "PersistentKeepalive", "Peer"), out var keepalive) &&
                keepalive > 0)
            {
                profile.PersistentKeepalive = keepalive;
                profileChanged = true;
            }

            var endpoint = Lines.Value(profile.RawConfig, "Endpoint", "Peer");
            var (host, port) = ParseEndpoint(endpoint);
            if (string.IsNullOrWhiteSpace(profile.Address) && !string.IsNullOrWhiteSpace(host))
            {
                profile.Address = host;
                profileChanged = true;
            }

            if (profile.Port <= 0 && port > 0)
            {
                profile.Port = port;
                profileChanged = true;
            }

            if (profileChanged)
            {
                profile.UpdatedAt = DateTimeOffset.Now;
                changed = true;
            }
        }

        return changed;
    }

    private static bool FillIfMissing(ProxyProfile profile, string propertyName, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        switch (propertyName)
        {
            case nameof(ProxyProfile.PrivateKey) when string.IsNullOrWhiteSpace(profile.PrivateKey):
                profile.PrivateKey = value;
                return true;
            case nameof(ProxyProfile.PublicKey) when string.IsNullOrWhiteSpace(profile.PublicKey):
                profile.PublicKey = value;
                return true;
            case nameof(ProxyProfile.PresharedKey) when string.IsNullOrWhiteSpace(profile.PresharedKey):
                profile.PresharedKey = value;
                return true;
            case nameof(ProxyProfile.InterfaceAddress) when string.IsNullOrWhiteSpace(profile.InterfaceAddress):
                profile.InterfaceAddress = value;
                return true;
            case nameof(ProxyProfile.Dns) when string.IsNullOrWhiteSpace(profile.Dns):
                profile.Dns = value;
                return true;
            case nameof(ProxyProfile.AllowedIPs) when string.IsNullOrWhiteSpace(profile.AllowedIPs):
                profile.AllowedIPs = value;
                return true;
            default:
                return false;
        }
    }

    private static (string Host, int Port) ParseEndpoint(string endpoint)
    {
        endpoint = endpoint.Trim();
        if (string.IsNullOrWhiteSpace(endpoint))
            return (string.Empty, 0);

        if (endpoint.StartsWith('['))
        {
            var endBracket = endpoint.IndexOf(']');
            if (endBracket > 1)
            {
                var host = endpoint[1..endBracket];
                var portText = endpoint[(endBracket + 1)..].TrimStart(':');
                return (host, int.TryParse(portText, out var port) ? port : 0);
            }
        }

        var lastColon = endpoint.LastIndexOf(':');
        if (lastColon <= 0 || lastColon == endpoint.Length - 1)
            return (endpoint, 0);

        return (endpoint[..lastColon], int.TryParse(endpoint[(lastColon + 1)..], out var parsedPort) ? parsedPort : 0);
    }

    private async Task SaveAllInternalAsync(List<ProxyProfile> profiles, CancellationToken cancellationToken)
    {
        var storedProfiles = profiles.Select(CreateStoredCopy).ToList();
        await WriteJsonAtomicallyAsync(_profilesFilePath, storedProfiles, cancellationToken);
    }

    private async Task<string?> ReadActiveProfileIdAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_activeProfileIdPath))
            return null;

        return await File.ReadAllTextAsync(_activeProfileIdPath, cancellationToken);
    }

    private static bool UnprotectStoredProfiles(List<ProxyProfile> profiles)
    {
        var changed = false;
        foreach (var profile in profiles)
            changed |= ProfileSecretProtector.UnprotectInPlace(profile);

        return changed;
    }

    private static ProxyProfile CreateStoredCopy(ProxyProfile profile) =>
        ProfileSecretProtector.ProtectForStorage(profile);

    private static async Task WriteJsonAtomicallyAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, value, JsonOptions, cancellationToken);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }
}






