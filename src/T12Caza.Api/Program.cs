using System.Text.Json;
using Akka.Actor;
using Akka.Hosting;
using Microsoft.AspNetCore.Http.Json;
using T12Caza.Api.Actors;
using T12Caza.Api.Data;
using T12Caza.Api.Domain;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.JsonWriterOptions = new JsonWriterOptions { Indented = false };
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    options.UseUtcTimestamp = true;
});

builder.Services.Configure<JsonOptions>(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

var mongoUri = Environment.GetEnvironmentVariable("MONGODB_URI");
if (string.IsNullOrWhiteSpace(mongoUri))
{
    builder.Services.AddSingleton<IDeviceStore, InMemoryDeviceStore>();
}
else
{
    builder.Services.AddSingleton<IDeviceStore>(_ => new MongoDeviceStore(mongoUri));
}

builder.Services.AddAkka("T12Caza", (akka, services) =>
    akka.WithActors((system, registry) =>
    {
        var store = services.GetRequiredService<IDeviceStore>();
        var loggerFactory = services.GetRequiredService<ILoggerFactory>();
        var supervisor = system.ActorOf(
            Props.Create(() => new DeviceSupervisorActor(store, loggerFactory)),
            nameof(DeviceSupervisorActor));
        registry.Register<DeviceSupervisorActor>(supervisor);
    }));

var app = builder.Build();

app.MapGet("/healthz", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/readyz", async (IDeviceStore store, CancellationToken cancellationToken) =>
{
    if (await store.IsReadyAsync(cancellationToken))
    {
        return Results.Ok(new { status = "ready" });
    }

    return Results.Json(new { status = "not-ready" }, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapPost("/api/devices", async (CreateDeviceRequest request, IDeviceStore store, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Name))
    {
        return Results.BadRequest(new { error = "Device name is required." });
    }

    var device = await store.RegisterDeviceAsync(
        request.Name.Trim(),
        string.IsNullOrWhiteSpace(request.Type) ? "default" : request.Type.Trim(),
        cancellationToken);
    return Results.Created($"/api/devices/{device.Id}", device);
});

app.MapGet("/api/devices", async (IDeviceStore store, CancellationToken cancellationToken) =>
    Results.Ok(await store.ListDevicesAsync(cancellationToken)));

app.MapGet("/api/devices/{deviceId}/attributes", async (
    string deviceId,
    IDeviceStore store,
    CancellationToken cancellationToken) =>
{
    var device = await store.FindDeviceAsync(deviceId, cancellationToken);
    return device is null
        ? Results.NotFound(new { error = "Device not found." })
        : Results.Ok(await store.GetAttributesAsync(device.Id, cancellationToken));
});

app.MapPut("/api/devices/{deviceId}/attributes/{scope}", async (
    string deviceId,
    string scope,
    Dictionary<string, JsonElement> values,
    IDeviceStore store,
    ActorRegistry actorRegistry,
    CancellationToken cancellationToken) =>
{
    if (scope is not ("client" or "server"))
    {
        return Results.BadRequest(new { error = "Attribute scope must be 'client' or 'server'." });
    }

    var device = await store.FindDeviceAsync(deviceId, cancellationToken);
    if (device is null)
    {
        return Results.NotFound(new { error = "Device not found." });
    }

    if (values.Count == 0 || values.Keys.Any(string.IsNullOrWhiteSpace))
    {
        return Results.BadRequest(new { error = "At least one named attribute is required." });
    }

    await actorRegistry.Get<DeviceSupervisorActor>().Ask<bool>(
        new UpdateDeviceAttributes(device.Id, scope, values),
        TimeSpan.FromSeconds(10),
        cancellationToken);
    return Results.Ok(await store.GetAttributesAsync(device.Id, cancellationToken));
});

app.MapPost("/api/v1/{deviceId}/telemetry", async (
    string deviceId,
    JsonElement payload,
    IDeviceStore store,
    ActorRegistry actorRegistry,
    CancellationToken cancellationToken) =>
{
    var device = await store.FindDeviceAsync(deviceId, cancellationToken);
    if (device is null)
    {
        return Results.NotFound(new { error = "Unknown device token or ID." });
    }

    if (!TryReadTelemetry(payload, out var values, out var timestamp, out var error))
    {
        return Results.BadRequest(new { error });
    }

    var point = await actorRegistry.Get<DeviceSupervisorActor>().Ask<TelemetryPoint>(
        new RecordTelemetry(device.Id, timestamp, values),
        TimeSpan.FromSeconds(10),
        cancellationToken);

    return Results.Accepted($"/api/telemetry/{device.Id}", new { success = true, timestamp = point.Timestamp });
});

app.MapGet("/api/telemetry/{deviceId}", async (
    string deviceId,
    int? limit,
    DateTimeOffset? from,
    IDeviceStore store,
    CancellationToken cancellationToken) =>
{
    var device = await store.FindDeviceAsync(deviceId, cancellationToken);
    if (device is null)
    {
        return Results.NotFound(new { error = "Device not found." });
    }

    var requestedLimit = limit ?? 100;
    if (requestedLimit is < 1 or > 1000)
    {
        return Results.BadRequest(new { error = "Limit must be between 1 and 1000." });
    }

    var points = await store.GetTelemetryAsync(device.Id, from, requestedLimit, cancellationToken);
    return Results.Ok(points);
});

app.Run();

static bool TryReadTelemetry(
    JsonElement payload,
    out Dictionary<string, JsonElement> values,
    out DateTimeOffset timestamp,
    out string error)
{
    values = [];
    timestamp = DateTimeOffset.UtcNow;
    error = string.Empty;

    if (payload.ValueKind != JsonValueKind.Object)
    {
        error = "Telemetry must be a JSON object.";
        return false;
    }

    var valueElement = payload;
    if (payload.TryGetProperty("values", out var wrappedValues))
    {
        valueElement = wrappedValues;
        if (payload.TryGetProperty("ts", out var timestampElement))
        {
            if (timestampElement.ValueKind == JsonValueKind.Number &&
                timestampElement.TryGetInt64(out var epochMilliseconds))
            {
                try
                {
                    timestamp = DateTimeOffset.FromUnixTimeMilliseconds(epochMilliseconds);
                }
                catch (ArgumentOutOfRangeException)
                {
                    error = "Telemetry 'ts' is outside the supported timestamp range.";
                    return false;
                }
            }
            else if (timestampElement.ValueKind == JsonValueKind.String &&
                     timestampElement.TryGetDateTimeOffset(out var parsedTimestamp))
            {
                timestamp = parsedTimestamp.ToUniversalTime();
            }
            else
            {
                error = "Telemetry 'ts' must be epoch milliseconds or an ISO-8601 timestamp.";
                return false;
            }
        }
    }

    if (valueElement.ValueKind != JsonValueKind.Object)
    {
        error = "Telemetry values must be a JSON object.";
        return false;
    }

    values = valueElement.EnumerateObject()
        .ToDictionary(property => property.Name, property => property.Value.Clone());

    if (values.Count == 0)
    {
        error = "At least one telemetry key is required.";
        return false;
    }

    return true;
}

public partial class Program;
