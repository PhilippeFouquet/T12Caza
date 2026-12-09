using Akka.Actor;
using Microsoft.Extensions.Logging;
using T12Caza.Api.Data;

namespace T12Caza.Api.Actors;

public sealed class DeviceSupervisorActor : ReceiveActor
{
    private readonly IDeviceStore _store;
    private readonly ILoggerFactory _loggerFactory;
    private readonly Dictionary<string, IActorRef> _deviceActors = new(StringComparer.Ordinal);

    public DeviceSupervisorActor(IDeviceStore store, ILoggerFactory loggerFactory)
    {
        _store = store;
        _loggerFactory = loggerFactory;

        Receive<RecordTelemetry>(message => GetDeviceActor(message.DeviceId).Forward(message));
        Receive<UpdateDeviceAttributes>(message => GetDeviceActor(message.DeviceId).Forward(message));
    }

    protected override void PostStop()
    {
        _deviceActors.Clear();
        base.PostStop();
    }

    private IActorRef GetDeviceActor(string deviceId)
    {
        if (_deviceActors.TryGetValue(deviceId, out var actor))
        {
            return actor;
        }

        actor = Context.ActorOf(
            Props.Create(() => new DeviceActor(deviceId, _store, _loggerFactory)),
            deviceId);
        _deviceActors.Add(deviceId, actor);
        return actor;
    }
}
