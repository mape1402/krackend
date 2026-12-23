# Runtime functional health

Krackend exposes a functional health snapshot that answers whether the Runtime is actually progressing work, not only whether its process is alive. The Web UI is available at `/runtime/health` when `AddOrchestratorRuntimeWebUI()` is configured.

The collector observes:

- Runtime admission and critical dependencies.
- Active saga pipeline counts.
- Dispatch, backchannel, timeout, and cancellation backlogs, including oldest age.
- Stalled instances eligible for automatic recovery.
- Completion p50, p95, p99, maximum, and percentage within the configured SLA.
- Recovery, timeout, lifetime, retention, and hot-state worker cycles.
- Process memory, CPU, GC heap, and thread-pool pressure.
- Optional replica membership and provider counters.
- An optional host-defined end-to-end functional pulse.

The browser and REST endpoints read an immutable in-memory snapshot. They never execute a storage query. Storage contributors run on the configured background cadence, use indexed aggregates or bounded samples, and have an independent timeout, so opening the dashboard cannot contend with saga transitions.

## Configuration

```json
{
  "Runtime": {
    "Health": {
      "Enabled": true,
      "CollectionIntervalSeconds": 10,
      "ContributorTimeoutSeconds": 3,
      "ForegroundQuietPeriodMilliseconds": 1000,
      "CompletionSlaSeconds": 10,
      "EvaluationWindowMinutes": 5,
      "AttentionAfterSeconds": 15,
      "StalledAfterSeconds": 30,
      "CriticalAfterSeconds": 60,
      "MaximumSampleSize": 1000,
      "MaximumIncidents": 100,
      "FunctionalPulseEnabled": false,
      "FunctionalPulseIntervalSeconds": 60,
      "FunctionalPulseTimeoutSeconds": 15
    }
  }
}
```

The defaults preserve the Runtime hot path: the first collection is deferred by one cadence, collection then runs every ten seconds, recent performance reads at most 1,000 rows, and recent health transitions are bounded in memory. Storage contributors reuse their last snapshot while intake, backchannel, or diagnostics work is active and refresh after the configured quiet period. If foreground traffic begins after a storage observation has already started, the observation is cancelled and yields without making intake wait. Entity Framework observations use read-uncommitted isolation because the dashboard is an eventually consistent operational view; its diagnostics cannot take locks that delay orchestration writes.

When the optional REST package is used, map its endpoints:

```csharp
app.MapKrackendOrchestrationsRuntimeApi(options =>
{
    options.RoutePrefix = "/api/runtime";
});
```

- `GET /api/runtime/health` returns only cached `status` and `observedOnUtc`. Probe responses never include internal reasons, messages, component identifiers, metrics or incidents.
- `GET /api/runtime/health/ready` returns `503` only when the Runtime is functionally unhealthy or closed.
- `GET /api/runtime/health/live` reports process liveness without checking dependencies.
- `GET /api/runtime/health/details` returns the full cached snapshot only for an authenticated caller satisfying `options.Authorization.DiagnosticsReadPolicy`. An empty policy denies detailed access. Existing global API policies still apply.

The health Web UI requires `OrchestratorRuntimeWebUIOptions.DiagnosticsPolicy`
for the detailed dashboard and all Snapshot, History and Incidents handlers. An
ordinary viewer sees only availability and the observation time, with an explicit
permission message. Restricted pages do not initialize diagnostic polling or show
unmeasured counts as zero. An empty policy denies details even to a signed-in user.
Configure a host policy with the appropriate verified role/claim mapping, for example:

```csharp
services.AddAuthorization(authorization => authorization.AddPolicy(
    "RuntimeDiagnostics", policy => policy.RequireAuthenticatedUser().RequireRole("DiagnosticsReader")));
services.AddOrchestratorRuntimeWebUI(options => options.DiagnosticsPolicy = "RuntimeDiagnostics");
// When mapping the optional REST module:
// options.Authorization.DiagnosticsReadPolicy = "RuntimeDiagnostics";
```

The role name above is an example, not a role assigned by Krackend. The host must
map its authenticated identity provider and provision/verify the intended access.
An authenticated username alone does not grant diagnostic access. Clients that
previously read the full snapshot from the probe routes must migrate to the
authorized details route. Status-code availability semantics remain unchanged.

## Replica provider: choose one

The Runtime core is provider-neutral. A host can run locally, select Redis fanout, or select CrowCast membership and gossip. Redis and CrowCast are optional and mutually exclusive; registering both fails during host construction.

Redis provides cross-replica UI fanout and resynchronization:

```csharp
var runtime = services.AddKrackendOrchestrationsRuntime();
runtime.AddRedisGossip(configuration);
```

```json
{
  "ConnectionStrings": { "Redis": "localhost:6379" },
  "Runtime": { "Gossip": { "Enabled": true } }
}
```

CrowCast adds membership, topology, coordinator visibility, artifact notifications, and coalesced UI invalidation. The host owns its transport and discovery choice:

```csharp
var runtime = services.AddKrackendOrchestrationsRuntime();
runtime.AddCrowCastGossip(
    options => options.ClusterName = "orders-runtime",
    crowCast =>
    {
        crowCast.UseAkka(options =>
        {
            options.HostName = configuration["CrowCast:Host"]!;
            options.Port = configuration.GetValue<int>("CrowCast:Port");
        });
        crowCast.UseStaticNodeDiscovery(
            new CrowCastEndpoint("runtime-1", 4053),
            new CrowCastEndpoint("runtime-2", 4053));
    },
    runtimeOptions => runtimeOptions.InvalidationCoalesceMilliseconds = 50);
```

CrowCast does not broadcast every saga transition. It collapses transition bursts into one invalidation message; each replica then resynchronizes its UI from durable state. This avoids multiplying hot-path work by the replica count.

## Functional pulse

The pulse is disabled unless the host registers `IRuntimeFunctionalPulseExecutor` and enables it. Its implementation should trigger one small synthetic orchestration through the real ingress, wait for its terminal result, and return stage timings.

```csharp
services.AddScoped<IRuntimeFunctionalPulseExecutor, CheckoutRuntimePulse>();
```

Synthetic instances should carry a dedicated health-pulse tag and short retention so they can be excluded from business metrics. A pulse failure affects functional health but does not block normal intake.

## Storage and migrations

The live snapshot stays outside the orchestration hot path, while Entity Framework hosts can persist bounded health history, grouped log incidents, and replica-resource observations for historical views. Those hosts must generate and apply their host-owned migration after updating the package. Custom storage providers can add their own scoped `IRuntimeHealthContributor`; REST and UI contracts remain unchanged.
