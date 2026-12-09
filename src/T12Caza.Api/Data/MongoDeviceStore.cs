using System.Text.Json;
using MongoDB.Driver;
using T12Caza.Api.Domain;

namespace T12Caza.Api.Data;

public sealed class MongoDeviceStore : IDeviceStore
{
    private readonly IMongoCollection<DeviceDocument> _devices;
    private readonly IMongoCollection<AttributeDocument> _attributes;
    private readonly IMongoCollection<TelemetryDocument> _telemetry;
    private readonly IMongoDatabase _database;

    public MongoDeviceStore(string connectionString)
    {
        var url = MongoUrl.Create(connectionString);
        _database = new MongoClient(url).GetDatabase(url.DatabaseName ?? "t12caza");
        _devices = _database.GetCollection<DeviceDocument>("devices");
        _attributes = _database.GetCollection<AttributeDocument>("attributes");
        _telemetry = _database.GetCollection<TelemetryDocument>("telemetry");
    }

    public async Task<DeviceRecord> RegisterDeviceAsync(string name, string type, CancellationToken cancellationToken)
    {
        var device = new DeviceRecord(
            Guid.NewGuid().ToString("N"),
            name,
            type,
            Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)),
            DateTimeOffset.UtcNow);
        await _devices.InsertOneAsync(new DeviceDocument
        {
            Id = device.Id,
            Name = device.Name,
            Type = device.Type,
            Token = device.Token,
            CreatedAt = device.CreatedAt
        }, cancellationToken: cancellationToken);
        return device;
    }

    public async Task<IReadOnlyList<DeviceRecord>> ListDevicesAsync(CancellationToken cancellationToken)
    {
        var documents = await _devices.Find(Builders<DeviceDocument>.Filter.Empty)
            .SortByDescending(device => device.CreatedAt)
            .ToListAsync(cancellationToken);
        return documents.Select(ToRecord).ToArray();
    }

    public async Task<DeviceRecord?> FindDeviceAsync(string idOrToken, CancellationToken cancellationToken)
    {
        var filter = Builders<DeviceDocument>.Filter.Or(
            Builders<DeviceDocument>.Filter.Eq(device => device.Id, idOrToken),
            Builders<DeviceDocument>.Filter.Eq(device => device.Token, idOrToken));
        var document = await _devices.Find(filter).FirstOrDefaultAsync(cancellationToken);
        return document is null ? null : ToRecord(document);
    }

    public async Task<DeviceAttributes> GetAttributesAsync(string deviceId, CancellationToken cancellationToken)
    {
        var documents = await _attributes.Find(attribute => attribute.DeviceId == deviceId)
            .ToListAsync(cancellationToken);
        return new DeviceAttributes(
            ReadAttributes(documents, "client"),
            ReadAttributes(documents, "server"));
    }

    public async Task SetAttributesAsync(
        string deviceId,
        string scope,
        IReadOnlyDictionary<string, JsonElement> values,
        CancellationToken cancellationToken)
    {
        foreach (var (key, value) in values)
        {
            var id = $"{deviceId}:{scope}:{key}";
            var filter = Builders<AttributeDocument>.Filter.Eq(attribute => attribute.Id, id);
            var update = Builders<AttributeDocument>.Update
                .SetOnInsert(attribute => attribute.Id, id)
                .SetOnInsert(attribute => attribute.DeviceId, deviceId)
                .SetOnInsert(attribute => attribute.Scope, scope)
                .SetOnInsert(attribute => attribute.Key, key)
                .Set(attribute => attribute.ValueJson, value.GetRawText())
                .Set(attribute => attribute.UpdatedAt, DateTimeOffset.UtcNow);
            await _attributes.UpdateOneAsync(
                filter,
                update,
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
        }
    }

    public async Task<TelemetryPoint> RecordTelemetryAsync(TelemetryPoint point, CancellationToken cancellationToken)
    {
        await _telemetry.InsertOneAsync(new TelemetryDocument
        {
            DeviceId = point.DeviceId,
            Timestamp = point.Timestamp,
            ValuesJson = JsonSerializer.Serialize(point.Values)
        }, cancellationToken: cancellationToken);
        return point;
    }

    public async Task<IReadOnlyList<TelemetryPoint>> GetTelemetryAsync(
        string deviceId,
        DateTimeOffset? from,
        int limit,
        CancellationToken cancellationToken)
    {
        var filter = Builders<TelemetryDocument>.Filter.Eq(point => point.DeviceId, deviceId);
        if (from is not null)
        {
            filter &= Builders<TelemetryDocument>.Filter.Gte(point => point.Timestamp, from.Value);
        }

        var documents = await _telemetry.Find(filter)
            .SortByDescending(point => point.Timestamp)
            .Limit(limit)
            .ToListAsync(cancellationToken);

        return documents.Select(document => new TelemetryPoint(
            document.DeviceId,
            document.Timestamp,
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(document.ValuesJson) ?? [])).ToArray();
    }

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _database.RunCommandAsync<MongoDB.Bson.BsonDocument>(
                new MongoDB.Bson.BsonDocument("ping", 1),
                cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoException)
        {
            return false;
        }
    }

    private static DeviceRecord ToRecord(DeviceDocument document) =>
        new(document.Id, document.Name, document.Type, document.Token, document.CreatedAt);

    private static Dictionary<string, JsonElement> ReadAttributes(
        IEnumerable<AttributeDocument> documents,
        string scope)
    {
        return documents.Where(attribute => attribute.Scope == scope)
            .ToDictionary(
                attribute => attribute.Key,
                attribute => JsonSerializer.Deserialize<JsonElement>(attribute.ValueJson));
    }

    private sealed class DeviceDocument
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty;
        public DateTimeOffset CreatedAt { get; set; }
    }

    private sealed class AttributeDocument
    {
        public string Id { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string Scope { get; set; } = string.Empty;
        public string Key { get; set; } = string.Empty;
        public string ValueJson { get; set; } = "null";
        public DateTimeOffset UpdatedAt { get; set; }
    }

    private sealed class TelemetryDocument
    {
        public string Id { get; set; } = $"{Guid.NewGuid():N}";
        public string DeviceId { get; set; } = string.Empty;
        public DateTimeOffset Timestamp { get; set; }
        public string ValuesJson { get; set; } = "{}";
    }
}
