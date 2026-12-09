using System.Collections.Concurrent;
using System.Text.Json;
using T12Caza.Api.Domain;

namespace T12Caza.Api.Data;

public sealed class InMemoryDeviceStore : IDeviceStore
{
    private readonly ConcurrentDictionary<string, DeviceRecord> _devices = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string DeviceId, string Scope), ConcurrentDictionary<string, JsonElement>> _attributes = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<TelemetryPoint>> _telemetry = new(StringComparer.Ordinal);

    public Task<DeviceRecord> RegisterDeviceAsync(string name, string type, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var token = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        var device = new DeviceRecord(Guid.NewGuid().ToString("N"), name, type, token, DateTimeOffset.UtcNow);
        _devices[device.Id] = device;
        return Task.FromResult(device);
    }

    public Task<IReadOnlyList<DeviceRecord>> ListDevicesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<DeviceRecord> devices = _devices.Values.OrderByDescending(device => device.CreatedAt).ToArray();
        return Task.FromResult(devices);
    }

    public Task<DeviceRecord?> FindDeviceAsync(string idOrToken, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var device = _devices.TryGetValue(idOrToken, out var byId)
            ? byId
            : _devices.Values.FirstOrDefault(candidate => candidate.Token == idOrToken);
        return Task.FromResult(device);
    }

    public Task<DeviceAttributes> GetAttributesAsync(string deviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var client = GetScope(deviceId, "client");
        var server = GetScope(deviceId, "server");
        return Task.FromResult(new DeviceAttributes(client, server));
    }

    public Task SetAttributesAsync(
        string deviceId,
        string scope,
        IReadOnlyDictionary<string, JsonElement> values,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = _attributes.GetOrAdd(
            (deviceId, scope),
            _ => new ConcurrentDictionary<string, JsonElement>(StringComparer.Ordinal));

        foreach (var (key, value) in values)
        {
            target[key] = value.Clone();
        }

        return Task.CompletedTask;
    }

    public Task<TelemetryPoint> RecordTelemetryAsync(TelemetryPoint point, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var queue = _telemetry.GetOrAdd(point.DeviceId, _ => new ConcurrentQueue<TelemetryPoint>());
        queue.Enqueue(point);

        while (queue.Count > 10_000 && queue.TryDequeue(out _))
        {
        }

        return Task.FromResult(point);
    }

    public Task<IReadOnlyList<TelemetryPoint>> GetTelemetryAsync(
        string deviceId,
        DateTimeOffset? from,
        int limit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = _telemetry.TryGetValue(deviceId, out var queue)
            ? queue.Where(point => from is null || point.Timestamp >= from.Value)
                .OrderByDescending(point => point.Timestamp)
                .Take(limit)
                .ToArray()
            : [];
        return Task.FromResult<IReadOnlyList<TelemetryPoint>>(result);
    }

    public Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(true);
    }

    private Dictionary<string, JsonElement> GetScope(string deviceId, string scope)
    {
        return _attributes.TryGetValue((deviceId, scope), out var values)
            ? values.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal)
            : new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    }
}
