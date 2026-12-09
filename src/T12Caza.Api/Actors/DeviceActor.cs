using Akka.Actor;
using System.Globalization;
using Microsoft.Extensions.Logging;
using T12Caza.Api.Data;
using T12Caza.Api.Domain;

namespace T12Caza.Api.Actors;

public sealed class DeviceActor : ReceiveActor
{
    private readonly string _deviceId;
    private readonly IDeviceStore _store;
    private readonly ILogger<DeviceActor> _logger;

    public DeviceActor(string deviceId, IDeviceStore store, ILoggerFactory loggerFactory)
    {
        _deviceId = deviceId;
        _store = store;
        _logger = loggerFactory.CreateLogger<DeviceActor>();

        ReceiveAsync<RecordTelemetry>(PersistTelemetryAsync);
        ReceiveAsync<UpdateDeviceAttributes>(UpdateAttributesAsync);
    }

    private async Task PersistTelemetryAsync(RecordTelemetry message)
    {
        var sender = Sender;
        try
        {
            var point = await _store.RecordTelemetryAsync(
                new TelemetryPoint(_deviceId, message.Timestamp, message.Values),
                CancellationToken.None);
            _logger.LogInformation(
                "Recorded telemetry ({EventName}) for device {DeviceId} at {Timestamp}; keys: {Keys}",
                "TelemetryRecorded",
                _deviceId,
                point.Timestamp.ToString("O", CultureInfo.InvariantCulture),
                string.Join(",", point.Values.Keys));
            sender.Tell(point);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "TelemetryPersistenceFailed {EventName} {DeviceId}",
                "TelemetryPersistenceFailed",
                _deviceId);
            sender.Tell(new Status.Failure(exception));
        }
    }

    private async Task UpdateAttributesAsync(UpdateDeviceAttributes message)
    {
        var sender = Sender;
        try
        {
            await _store.SetAttributesAsync(
                _deviceId,
                message.Scope,
                message.Values,
                CancellationToken.None);
            _logger.LogInformation(
                "Updated device attributes ({EventName}) for device {DeviceId} in {Scope} scope; keys: {Keys}",
                "DeviceAttributesUpdated",
                _deviceId,
                message.Scope,
                string.Join(",", message.Values.Keys));
            sender.Tell(true);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "DeviceAttributeUpdateFailed {EventName} {DeviceId} {Scope}",
                "DeviceAttributeUpdateFailed",
                _deviceId,
                message.Scope);
            sender.Tell(new Status.Failure(exception));
        }
    }
}

public sealed record RecordTelemetry(
    string DeviceId,
    DateTimeOffset Timestamp,
    Dictionary<string, System.Text.Json.JsonElement> Values);

public sealed record UpdateDeviceAttributes(
    string DeviceId,
    string Scope,
    Dictionary<string, System.Text.Json.JsonElement> Values);
