using System.Text.Json;

namespace T12Caza.Api.Domain;

public sealed record DeviceRecord(
    string Id,
    string Name,
    string Type,
    string Token,
    DateTimeOffset CreatedAt);

public sealed record TelemetryPoint(
    string DeviceId,
    DateTimeOffset Timestamp,
    Dictionary<string, JsonElement> Values);

public sealed record DeviceAttributes(
    Dictionary<string, JsonElement> Client,
    Dictionary<string, JsonElement> Server);

public sealed record CreateDeviceRequest(string Name, string? Type);
