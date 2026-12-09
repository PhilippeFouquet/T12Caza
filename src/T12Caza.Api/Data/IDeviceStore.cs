using System.Text.Json;
using T12Caza.Api.Domain;

namespace T12Caza.Api.Data;

public interface IDeviceStore
{
    Task<DeviceRecord> RegisterDeviceAsync(string name, string type, CancellationToken cancellationToken);

    Task<IReadOnlyList<DeviceRecord>> ListDevicesAsync(CancellationToken cancellationToken);

    Task<DeviceRecord?> FindDeviceAsync(string idOrToken, CancellationToken cancellationToken);

    Task<DeviceAttributes> GetAttributesAsync(string deviceId, CancellationToken cancellationToken);

    Task SetAttributesAsync(
        string deviceId,
        string scope,
        IReadOnlyDictionary<string, JsonElement> values,
        CancellationToken cancellationToken);

    Task<TelemetryPoint> RecordTelemetryAsync(TelemetryPoint point, CancellationToken cancellationToken);

    Task<IReadOnlyList<TelemetryPoint>> GetTelemetryAsync(
        string deviceId,
        DateTimeOffset? from,
        int limit,
        CancellationToken cancellationToken);

    Task<bool> IsReadyAsync(CancellationToken cancellationToken);
}
