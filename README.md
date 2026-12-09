# T12 Caza

A local .NET 9 device and telemetry console inspired by ThingsBoard Community Edition 4.3. The solution contains two independently buildable OpenChoreo components:

- `src/T12Caza.Api` — ASP.NET Core API, Akka.NET device actors, and MongoDB/in-memory storage.
- `src/T12Caza.Web` — responsive dashboard and a same-origin API proxy.

Both containers listen on port `8080`. Each service has its own multi-stage `Dockerfile` and OpenChoreo `workload.yaml`; use the service directory as its source `appPath` so its Dockerfile builds independently.

## Run locally

Requires the .NET 9 SDK. With `MONGODB_URI` unset, the API uses an in-memory store; no database or Docker is needed.

Start the API:

```powershell
dotnet run --project src\T12Caza.Api
```

In another terminal, start the dashboard:

```powershell
dotnet run --project src\T12Caza.Web
```

Open <http://localhost:5081>. The dashboard proxies `/api/*` to `API_BASE_URL`, which defaults to `http://localhost:5080` locally. Set `API_BASE_URL` when running the web component on its own or when connecting it to the API in an OpenChoreo project. Its workload descriptor binds that variable to the `t12caza-api` HTTP endpoint.

To persist data in MongoDB, set `MONGODB_URI` for the API, for example:

```powershell
$env:MONGODB_URI = "mongodb://localhost:27017/t12caza"
dotnet run --project src\T12Caza.Api
```

The in-memory store is process-local and capped at 10,000 telemetry points per device; its contents are lost when the API restarts. MongoDB storage is persistent.

## API

- `GET /healthz` and `GET /readyz` — liveness and storage readiness.
- `POST /api/devices` with `{"name":"Room sensor","type":"temperature-sensor"}` — register a device and return its ID and generated device token.
- `GET /api/devices` — list devices.
- `GET /api/devices/{deviceId}/attributes` — get client/server attributes.
- `PUT /api/devices/{deviceId}/attributes/{client|server}` — merge JSON key-values, e.g. `{"firmware":"1.2.0"}`.
- `POST /api/v1/{deviceToken}/telemetry` — write telemetry; accepts a flat JSON object or `{"ts":1735689600000,"values":{"temperature":22.4}}`. Device ID also works in place of its token.
- `GET /api/telemetry/{deviceId}?limit=100&from=2025-01-01T00:00:00Z` — query recent readings (limit 1–1000).

Telemetry writes are routed by device ID through the Akka.NET `DeviceSupervisorActor` to a device-specific `DeviceActor`. Structured JSON console logs include the device ID, timestamp, and telemetry keys.

## Build component images

Run each Docker build from the repository root, using the corresponding service directory as its build context:

```powershell
docker build -f src\T12Caza.Api\Dockerfile src\T12Caza.Api
docker build -f src\T12Caza.Web\Dockerfile src\T12Caza.Web
```

For OpenChoreo source builds, set `appPath` to `src/T12Caza.Api` or `src/T12Caza.Web` and select the platform's Dockerfile workflow. The API descriptor exposes its HTTP endpoint. The web descriptor depends on the API component endpoint and receives its address as `API_BASE_URL`; the web server proxies browser API requests through that internal connection.

## Solution

```powershell
dotnet build T12Caza.sln
```
