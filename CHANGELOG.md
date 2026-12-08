# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [Unreleased]

- No unreleased changes.

------

## [v6.6.1] - 2026-12-08

### Added

- Add library-owned feature flags for the complete Control Plane and Runtime artifact-distribution endpoint modules.

### Changed

- Keep host endpoint mapping unconditional while allowing configuration to omit every Control Plane-to-Runtime push, pull, token, acknowledgement, and deployment route.

### Removed

- Remove the Runtime artifact import-candidate action, inspection dialog, and apply workflow from the Runtime Web UI.

### Upgrade notes

- This patch requires no database migration. Distribution endpoints remain enabled by default for upgrade compatibility. Set `ControlPlane:Distribution:Endpoints:Enabled` or `Runtime:Distribution:Endpoints:Enabled` to `false` to prevent the corresponding library from registering any communication route; disabled routes resolve as `404`.

------

## [v6.6.0] - 2026-12-06

### Added

- Add a cached Runtime functional-health dashboard with throughput, ingress and replica capacity, process resources, heartbeat history, dependency continuity, and grouped warning/error incidents.
- Add liveness, readiness, and detailed health endpoints, bounded durable health history, traffic counters, replica resource projections, and an optional host-defined end-to-end functional pulse.
- Add the optional `Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast` adapter for replica membership, topology, coordinator diagnostics, artifact gossip, and coalesced UI invalidation.
- Add `Krackend.Sagas.Orchestrations.WebUI.Roadmaps`, a shared roadmap component used by Control Plane reviews and artifacts and by Runtime artifact details, including read-only ingress inventory and forward/compensation views.
- Add explicit compensation plans with their own stages, tasks, parallel groups, conditions, reverse forward-backbone placement, forward-to-compensation relations, and durable Runtime plan execution.
- Add an optional provider-specific messaging routing scope that adapters may map to a subscription, exchange, namespace, or equivalent routing boundary.

### Changed

- Redesign Control Plane roadmap authoring around one shared forward/compensation surface with contextual insertion, drag-and-drop ordering, undo/redo, inline gates, element drawers, and ButterMorph-backed schema, transformation, and validation editing.
- Validate deployability when a version review is requested, expose reviews at durable URLs with roadmap previews, and derive release progress from target delivery and activation outcomes.
- Allow corrected release plans for the same artifact instead of requiring a new orchestration version when the selected deployment strategy was wrong.
- Preserve disabled stages and tasks when creating a new version and keep rollout, deprecation, rollback, and ready-state transitions consistent across Control Plane and Runtime.
- Keep Redis and CrowCast as mutually exclusive optional replica providers selected by the host; Runtime core, health contracts, and the shared dashboard remain provider-neutral.
- Serve dashboard health from bounded background snapshots so browser refreshes never query durable storage or enter the saga hot path.

### Fixed

- Stop the version replaced by a rollout from continuing to appear Ready, and complete release status when all target acknowledgements reach a terminal outcome.
- Restore rollback lifecycle transitions and ingress projection state across direct, rollout, deprecated, and archived artifact scenarios.
- Keep roadmap connectors, parallel lanes, insertion controls, drawers, focus mode, and contextual actions visible and aligned without obscuring tasks or resetting the canvas after edits.
- Keep retry, timeout, schema-binding, execution-condition, and parallel-group editing consistent with the previous editor while using the new visual authoring surface.

### Upgrade notes

- Control Plane EF hosts must generate and apply a host-owned migration for compensation plans, stages, tasks, branch rules, parallel groups, relations, forward-backbone placement, parallel-group ordering, and parallel-group execution conditions.
- Runtime EF hosts must generate and apply a host-owned migration for compensation-plan executions, compensation execution links, bounded health history, grouped log incidents, and replica-resource projections before deploying 6.6 artifacts or enabling durable dashboard history.
- Existing artifacts and drafts without an explicit compensation plan remain readable. Artifacts that contain the new compensation plan require a 6.6 Runtime; upgrade Runtime nodes before deploying those artifacts.
- Hosts using CrowCast add `Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast` and configure one CrowCast transport/discovery strategy. Redis and CrowCast replica providers are alternatives; existing Redis hosts require no provider change.
- The messaging routing scope is optional and stored in the existing task configuration JSON, so it requires no schema migration. Blank values retain the provider's previous routing behavior.

------

## [v6.5.2] - 2026-11-24

### Added

- Add the optional Redis saga-aggregate hot-state provider with isolated projection lanes and asynchronous durable projection; EF storage remains the direct durable path when Redis hot state is not configured.
- Add SQL Server provider extensions that contribute portable physical storage structures to host-owned EF models and migrations.

### Changed

- Package the portable SQL Server runtime physical model so host-owned EF migrations generate the required catalog, deadline, and recovery indexes with their covering columns.
- Distribute `TaskExecutions` writes across a bucketed clustered index and apply row compression, fill factors, and ordered clustered storage to the hot dispatch tables without requiring In-Memory OLTP.
- Keep timeout and reconciliation scans out of the foreground hot path while retaining a bounded maximum deferral for recovery work.

### Fixed

- Preserve parallel runtime intake under sustained load without carrying unfinished work into the next scheduled block.
- Remove startup-time schema mutation and elevated database permissions from the runtime host; database changes are now emitted through host-owned EF migrations and deployment scripts.
- Pin the SQL Server provider to the patched `System.Security.Cryptography.Pkcs` line so published packages do not resolve the vulnerable transitive version from `Microsoft.Data.SqlClient`.
- Recover compensation dispatches through short-lived durable claims while transport work runs outside the saga lease, including expired claims left by a stopped Runtime process.
- Repair overdue response timers and missing dispatch work without blocking live trigger and backchannel traffic.
- Keep staged ingress routes out of active selection and retry transient rollout or rollback projection failures instead of marking the operation terminal prematurely.

### Upgrade notes

- Update `Krackend.Sagas.Orchestrations.Runtime.Storage.EntityFramework.SqlServer`, call `UseKrackendSqlServerRuntime()` in both runtime and design-time storage, and generate a host-owned EF migration. The package automatically contributes its indexes and storage structures to the migration model.
- Generate an idempotent EF script and have a DBA apply it before deploying the runtime. The application identity needs only DML permissions afterward; optional database-wide tuning remains an explicit DBA choice and is not required by the runtime.
- The row-store model works on SQL Server and Azure SQL Database. `OPTIMIZE_FOR_SEQUENTIAL_KEY` is applied only on SQL Server 2019 or newer; older supported versions skip that optional setting.

------

## [v6.5.1] - 2026-11-23

### Changed

- Keep independent orchestration activations fully parallel while batching each activation into one storage commit and allowing durable dispatch work to continue after the instance lease is released.
- Repair overdue response timeouts in bounded parallel instance groups while yielding immediately to live trigger, callback, and diagnostic traffic.
- Page Runtime instance and history grids without an exact-count scan on every block request.
- Add fixed and variable sustained-load profiles with burst, trend, percentile, and end-to-end drain reporting.

### Fixed

- Recover overdue response timeouts without attaching a second copy of an entity already tracked by the active saga mutation.
- Reuse the authoritative tracked orchestration aggregate throughout timeout, retry, compensation, and stop decisions, preventing stale revisions from aborting recovery.
- Preserve a newly created compensation as an insert when its durable dispatch intent is enriched in the same deferred activation batch, preventing endless recovery conflicts.
- Align newest-first instance paging with a descending `StartedOnUtc, Id` index so SQL Server memory-optimized storage no longer scans and sorts the complete history for each 25-row grid block.
- Preserve Runtime dashboard data when asynchronous statistics projection is disabled by falling back to canonical execution state, and bound successful history retention outside the hot path.

### Upgrade notes

- This release adds no database fields or data migration. SQL Server memory-optimized hosts should create or rebuild `IX_OrchestrationInstances_StartedOnUtc_Id` as descending on both keys; the demo Runtime host reconciles it automatically at startup. Existing overdue instances are repaired by the normal bounded Runtime reconciliation pass after deployment; no direct data update is required.

------

## [v6.5.0] - 2026-11-18

### Changed

- Update Mule durable actions, Entity Framework Core, Redis FastLane, and test in-memory packages to 2.3.2.

### Fixed

- Renew orchestration instance leases in a separate dependency-injection scope so lease renewal cannot concurrently use the saga's EF context. Lease ownership is scoped to the coordinator, allowing nested work while independently scoped work must acquire its own lease.
- Keep periodic reconciliation from rejecting healthy trigger and backchannel intake while recovery work runs. Scheduled Mule notifications no longer retain the originating saga's execution context or scoped services.

### Upgrade notes

- This release adds no database fields or migrations. Hosts continue to configure their own EF provider and storage.
- Mule 2.3.2 does not quarantine a Redis FastLane terminal action whose durable record is missing; that separate fix is not included in this release.

------

## [v6.4.2] - 2026-11-14

### Changed

- Update Zoorce to 1.4.0 and use the Verdant preset as the shared green theme base, while preserving host-configured light and dark palettes.

### Fixed

- Resume persisted callback and timeout results when durable work is replayed after a Runtime restart, without applying the same result twice or advancing an outdated attempt.
- Protect responses accepted before their deadline from competing timeouts while callback processing recovers, and allow timeout repair to progress past inconsistent records.
- Reject intake when no buffer is configured and close Runtime admission with a diagnostic when required failure-event projection fields are unavailable.

### Upgrade notes

- No new database fields or migrations are required by this release. Hosts must already have applied the failure-event projection migrations introduced in v6.4.0.
- Response ordering and redelivery require instance coordination, synchronized UTC clocks, a durable transport configured for redelivery, and `OnHandlerSuccess`. Custom storage implementations should provide the paged timeout-repair and durable-action state capabilities described in the [Sagas configuration reference](docs/krackend-sagas-api-configuration.md#response-and-timeout-recovery).

------

## [v6.4.1] - 2026-11-12

### Fixed

- Prioritize expired task response deadlines over legacy waits without a projected deadline, preventing those waits from filling the timeout repair batch ahead of expired parallel tasks.
- Recover a missing task waiting timestamp from the confirmed dispatch during saga reconciliation, and process an expired projected deadline even when the waiting timestamp is missing.
- Validate the current attempt and its confirmed dispatch before applying a timeout or its grace period.

------

## [v6.4.0] - 2026-11-12

### Added

- Add Runtime dashboard, Statistics, Instances, and History views with AG Grid, Apache ECharts, infinite scrolling, row inspectors, and real failure-cause statistics.
- Project failure events as they occur and progressively reconstruct historical failure events and their orchestration scope in bounded batches.
- Add instance diagnostics for attempts, task metadata, formatted JSON payloads, trace IDs, and copy actions.

### Changed

- Migrate the remaining Control Plane and Runtime catalog grids to AG Grid, retaining card views, and use contextual return routes and a shared configurable green theme.
- Group draft, import, creation, and paste actions in Zoorce speed dials. Creating a draft opens its roadmap directly.
- Cache artifacts within timeout repair passes, avoiding a separate artifact lookup for each instance sharing a version.

### Fixed

- Recover unfinished parallel tasks after a sibling fails or is cancelled, and prevent completion while parallel work remains unresolved.
- Exclude disabled design stages and tasks from instance details while retaining tasks skipped by conditions.
- Improve ButterMorph designer contrast for light and dark host themes and provide an EF migration for the Control Plane designer concurrency tokens.

### Upgrade notes

- Runtime EF hosts must add the `SagaFailureEvents` and `SagaFailureBackfillCheckpoints` storage entities and their indexes, including the orchestration key, version, and scope projection fields. The SQL Server sample includes `AddSagaFailureProjection` and `AddFailureEventScope` migrations. Historical failure statistics are rebuilt gradually while statistics scheduling is enabled; counts may be incomplete until backfill finishes.
- The Control Plane SQL Server sample now includes `AddDesignConcurrencyTokens` for existing databases missing the `ConcurrencyToken` fields on stages, tasks, and triggers. Hosts own their provider configuration and migrations; see the [storage guidance](README.md#sagas-orchestrations) for existing writers and MongoDB documents.
- Custom dashboard readers must implement `ISagaStatisticsCohortActivityReader` for the cohort-scoped activity view. See the [Sagas configuration reference](docs/krackend-sagas-api-configuration.md) for projection and diagnostics capabilities.

------

## [v6.3.0] - 2026-11-08

### Added

- Project the effective maximum lifetime, Idle duration, and UTC expiration deadline onto each orchestration instance. Recovery starts a new execution window using the projected policy.
- Project policies for recoverable legacy instances at runtime startup in lease-protected batches. The backfill preserves existing Idle deadlines and retries instances whose leases or artifacts are unavailable.

### Fixed

- Query Running instances directly by their indexed expiration deadline rather than scanning candidates against artifact policies. Entering Idle uses the instance's projected Idle duration.
- Keep EF tracking bounded to each processing batch and preserve optimistic concurrency when a fresh instance replaces an older locally tracked copy.

### Upgrade notes

- Runtime hosts must add nullable `MaxInstanceDurationSeconds`, `IdleDurationSeconds`, and `ExpiresOnUtc` fields and an index on `(Status, ExpiresOnUtc, Id)` to instance storage. The SQL Server sample provides a migration; each host owns its provider configuration and migrations.
- Stop older Runtime writers during the upgrade because they do not populate the new projection. A null maximum identifies an unprojected legacy instance; zero disables expiration. The startup backfill processes recoverable legacy instances and retries unavailable rows on a later scan.
- Custom instance repositories must implement `IOrchestrationExpirationRepository` to support projected expiration scans and the legacy backfill. The runtime does not fall back to scanning artifact policies.

------

## [v6.2.0] - 2026-11-06

### Added

- Configure maximum instance lifetime and the Idle window per orchestration version in the Control Plane. Unconfigured versions inherit runtime defaults of 24 hours and 20 minutes.
- Supervise existing Running instances at startup and on a configurable interval, transitioning expired instances through Idle to DeadLettered so inactive versions can eventually be archived.
- Recover instances of archived versions using their backchannel without re-enabling triggers; retire the temporary backchannel after the recovered work and its leases finish.
- Request a staged rollback from the Runtime UI. The target's triggers are restored, the replaced versions' exclusive triggers are disabled, and existing backchannels remain available.

### Changed

- Stage rollout and rollback trigger handoffs, track their outcomes, preserve active instance callbacks, and refresh runtime replicas after rollback. Shared Pigeon consumers are retained while their routing changes.
- Use atomic provider-neutral EF updates for instance leases and batched scans for lifetime policies and archived recovery cleanup.

### Upgrade notes

- Hosts must add nullable integer `MaxInstanceDurationSeconds` and `IdleDurationSeconds` fields to the Control Plane `Design.OrchestrationVersions` table or equivalent collection. The SQL Server sample provides a migration. No Runtime policy columns are added. Hosts own their provider configuration and migrations.
- The first lifetime scan runs at startup, then daily by default. Detection may take up to an additional scan interval. Set a version's maximum lifetime to zero to disable expiration for that version, or adjust runtime defaults before upgrading.
- Pigeon staged operations require `OnHandlerSuccess` and a transport supporting retry/redelivery. Pigeon 4.2.0 does not confirm broker consumer readiness; without an optional host-provided `IPigeonConsumerReadiness`, the runtime proceeds after registration and cannot automatically roll back a later consumer startup failure.
- EF runtime storage requires a provider supporting atomic server-side `ExecuteUpdate` and transactions for coordinated operations. EF Core InMemory does not support atomic leases; use Krackend's in-memory runtime storage for non-durable tests.

------

## [v6.1.1] - 2026-11-04

### Fixed

- Publish a successful orchestration callback when Pigeon skips a command already processed by SquirrelBox, preserving the original orchestration metadata without rerunning the handler. The callback does not reconstruct the original business response payload.
- Move roadmap paste actions into a compact floating menu and replace copy confirmations with a non-blocking toast.

------

## [v6.1.0] - 2026-11-04

### Added

- Added explicit reconciliation for stalled orchestration instances, with durable-work inspection and recovery from the Runtime UI.
- Added cloning of roadmap tasks, stages, and triggers, and clipboard copy and paste between roadmaps.
- Added optional SQL Server and MongoDB runtime EF model configuration packages; hosts remain responsible for selecting and configuring their providers.

### Changed

- Projected orchestration version and progress onto runtime instances so the instances grid no longer resolves an artifact for each row. Disabled tasks are excluded and skipped tasks count as completed.
- Reduced runtime instance-detail, dashboard, statistics-backfill, and parallel-decision overhead; added optional SQL Server statistics indexes.
- Updated ButterMorph to 2.1.5 and KnOwl.Contracts to 2.4.3. Contract autocomplete now uses KnOwl's bounded server-side search and transfers summaries instead of the complete schema catalog. KnOwl Control Plane 2.4.3 or later and a storage provider supporting that search are required.
- Updated the orchestration client to handle Pigeon typed consume decisions and the corresponding SquirrelBox integration.

### Fixed

- Fixed response-timeout processing under lease contention and recovery of overdue waits.
- Fixed designer navigation and refreshed schema contexts when trigger or task contracts change; protected simultaneous saves of the same mapping or condition against lost updates.
- Prevented capture dialogs from closing when users click outside them.

### Upgrade notes

- Hosts own their EF migrations. Runtime hosts must add the instance progress projection fields; SQL Server hosts can apply the sample migrations and provider-specific indexes where appropriate.
- Existing Control Plane databases require the `ConcurrencyToken` fields described in the README. Initialize existing rows or documents and drain older Control Plane instances before deploying the new version.
- The designer save protection covers concurrent edits of the same mapping or condition. Atomic protection against contract or metadata changes occurring during a save remains pending.

------

## [v6.0.0] - 2026-10-30

### Breaking Changes

- Replaced the direct orchestration-version lifecycle with a review-governed workflow. New work starts as a draft, enters a lifecycle review, and only creates a deployed artifact when an approved review is explicitly applied. Integrations that deployed, deprecated, or archived versions directly must move to review and deployed-artifact operations.
- Changed release inputs from version snapshots to immutable deployed artifacts. A release now delivers a `NewVersion`, `Deprecated`, or `Archived` artifact through its selected direct or rollout strategy.
- Targeted all Krackend runtime libraries, hosts, and samples to .NET 10. Applications consuming those packages must run on .NET 10 or later; the Roslyn analyzer remains compatible with `netstandard2.0`.
- Added durable Control Plane and Runtime storage state for lifecycle reviews, artifact history, timeout ownership, cancellation intent, and runtime statistics. Hosts that own EF migrations must apply the corresponding schema migrations before upgrading.

### Added

- Added lifecycle reviews with independent approval and application state for deploy, deprecate, and archive operations. Reviews support approval, rejection with optional comments, abort, and an explicit apply step.
- Added compact deployed lifecycle artifacts for new versions, deprecations, and archives, plus artifact provenance on Runtime history and release delivery.
- Added export and import of orchestration-version packages. Eligible versions can be exported, and importing into a selected orchestration always creates a new draft rather than copying the source lifecycle state.
- Added direct and rollout release strategies, runtime artifact pull recovery, and explicit handling for archived artifacts so their ingress is no longer activated.
- Added durable task-dispatch replay, targeted saga replay, dispatch-cancellation intent and physical cancellation recovery, stale dispatch fencing, and compensation-delivery recovery.
- Added one durable response-timeout action per awaited task response. Callback and timeout races are serialized by the orchestration lease; retries run before a recoverable saga is dead-lettered.
- Added an `Idle` reconciliation state with a 20-minute window before a stalled recoverable instance becomes dead-lettered.
- Added durable runtime statistics projections, independently loaded dashboards, scoped Statistics and History workspaces, compact SignalR deltas, and live saga-detail updates for multi-replica Runtime hosts.
- Added terminal Pigeon consume-decision observation. A terminal reject becomes a non-retryable orchestration failure rather than being retried as a transient consumer outcome.
- Added complete client exception diagnostics to orchestration execution-result metadata, including the exception type, inner exceptions, and stack trace by default. Hosts can redact details or omit the stack trace through client options.

### Changed

- Changed orchestration lifecycle, artifact delivery, and release selection to preserve a clear immutable record of what was reviewed, applied, and delivered to each Runtime node.
- Changed Runtime public instance status reporting to consolidate engine-level states into `Running`, `Idle`, `Completed`, `DeadLettered`, and `Failed` for operator-facing monitoring.
- Changed Mule runtime integration to use capacity profiles and isolated lanes for trigger intake, callbacks, dispatch, response timeouts, statistics, and artifact lifecycle work so dispatch pressure cannot starve critical work.
- Changed client Pigeon and runtime Pigeon integrations to the current Pigeon decision and metadata surfaces while retaining transport-owned business-payload serialization.
- Changed Control Plane and Runtime web experiences to the Zoorce shell, configurable host palettes/title context, database-paged catalogs, lifecycle dialogs, runtime dashboards, and focused saga diagnostics.

### Fixed

- Fixed timeout lifecycle races and stale timeout actions so an accepted callback clears the owned timer and terminal instances no longer retain dispatch work that can run later.
- Fixed terminal saga recovery so only explicitly recoverable terminal states may be replayed.
- Fixed runtime artifact pull acknowledgement and rejection handling, including archived releases and candidate transfer.
- Fixed client metadata propagation and terminal Pigeon rejection handling so outgoing behavior remains deterministic without overriding domain metadata or retrying a terminal consumer decision.

------

## [v5.3.0] - 2026-10-14

- ### Breaking Changes

  - Changed `EventSnapshotRecord.SnapshotId` from `Guid` to a string ULID and changed snapshot candidates from the composite `(StreamName, StreamId)` primary key to the string ULID `CandidateId`; existing databases require a migration before upgrading.
  - Removed `ConfigureEventIdProperty`, `EventIdPropertyBuilderExtensions`, and `UlidEventIdToBytesConverter`; hosts must migrate to `Keys`, `Events`, `Snapshots`, `SnapshotCandidates`, `UlidPropertyBuilderExtensions`, and `UlidStringToBytesConverter`.

- ### Added

  - Added host-owned EF Core mapping callbacks for all event, snapshot, and snapshot-candidate fields, including global and per-store event configuration.
  - Added shared ULID key configuration with portable text storage and optional 16-byte value conversion.

- ### Changed

  - Standardized Event Sourcing table primary keys on string ULIDs: `EventId`, `SnapshotId`, and `CandidateId`.
  - Changed snapshot candidates to use `CandidateId` as the primary key while retaining a unique `(StreamName, StreamId)` index.
  - Changed EF Core storage defaults to consistent bounded lengths while leaving payload and metadata storage provider-neutral.
  - Changed typed and raw event persistence to share the same host-configured EF model.

------

## [v5.2.3] - 2026-10-14

- ### Fixed

  - Fixed `Krackend.Sagas.Orchestrations.Client.Messaging.Pigeon` metadata propagation so outgoing metadata generated by earlier publish interceptors takes precedence and propagated metadata only fills missing keys.
  - Fixed orchestration response publishing when outgoing and propagated metadata contain the same key, preventing duplicate `RawMetadata` failures without relying on interceptor registration order or domain-specific metadata names.

------

## [v5.2.2] - 2026-10-14

- ### Changed

  - Changed `Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl` to use `KnOwl.Contracts` `2.4.2` and the current `ContractKey` artifact model.
  - Changed the KnOwl schema registry adapter to support configurable Control Plane catalog route templates and host-provided request configuration for authenticated catalog calls.

- ### Fixed

  - Fixed KnOwl deployed contract discovery for event and command artifacts returned with `contractKey`, while keeping compatibility with legacy `topic` catalog responses.

------

## [v5.2.1] - 2026-10-14

- ### Changed

  - Changed ButterMorph dependencies to `2.1.3` across Control Plane design, schema design, runtime transformation, validation, and Razor designer packages.
  - Changed orchestration client publishing so `UseOrchestration` and `EmitEvent` pass the original business payload object to the configured transport adapter instead of serializing it to `JsonNode` before publication.

- ### Fixed

  - Fixed client-side transport serialization ownership so Pigeon and custom orchestration client adapters can apply their own payload serialization behavior while Krackend still composes orchestration metadata and runtime ingress normalizes received payloads for saga execution.

------

## [v5.2.0] - 2026-10-12

- ### Added

  - Added `Krackend.Sagas.Orchestrations.WolfAuth`, an optional host-owned WolfAuth/ASP.NET Core authentication integration for the shared WebUI shell, login gate, challenge endpoint, logout endpoint, and authenticated-user shell menu.

- ### Changed

  - Changed ButterMorph dependencies to `2.1.0` across Control Plane design, schema design, runtime transformation, validation, and Razor designer packages.
  - Changed the Control Plane overview into a richer KnOwl-style landing page with hero, quick access cards, platform overview, and getting-started guidance.
  - Changed Control Plane and Runtime REST API authorization options to accept host-defined policy names without depending on Krackend-owned security defaults.
  - Changed sample Control Plane and Runtime hosts to opt into the new WolfAuth integration surface when the host configures authentication.
  - Increased orchestration security and client execution-context coverage to keep branch coverage above 99%.

- ### Removed

  - Removed Krackend-owned authentication/authorization security packages and storage from the orchestration package family; users, roles, permissions, and authentication providers now belong to the host/WolfAuth setup.

------

## [v5.1.1] - 2026-10-07

- ### Added

  - Added Spider `EmitEvent` pipeline extensions for publishing orchestration trigger events with the same routing surface as `UseOrchestration`, while preserving `UseOrchestration` for saga replies and backward compatibility.

- ### Changed

  - Changed client event publication metadata so new emitted events receive fresh `Krackend.Sagas.Orchestrations.Trigger.Metadata` while preserving incoming saga trace context under `Krackend.Sagas.Orchestrations.Origin.Metadata`.
  - Changed Pigeon client/runtime metadata propagation to carry the new origin metadata entry alongside trigger and transversal metadata without duplicating propagation envelopes.

- ### Fixed

  - Fixed composed client pipelines so services can emit one or more events and still reply to an existing orchestration through `UseOrchestration` in the same Spider consumer flow.

------

## [v5.1.0] - 2026-10-07

- ### Added

  - Added runtime operational monitoring with dependency probes, admission control, and adapter-facing degradation handlers so hosts can react consistently when runtime dependencies become unavailable.
  - Added durable runtime reconciliation that processes due timeouts and advances recoverable orchestration instances from persisted state after transient failures or orchestrator restarts.
  - Added Entity Framework and in-memory primary-persistence probes, plus Redis gossip dependency probing so Redis failures degrade the runtime without replacing the durable store as the source of truth.
  - Added Pigeon runtime degradation handling so messaging ingress can translate runtime closed/degraded states without coupling the engine to a specific transport.

- ### Changed

  - Changed runtime ingress, startup, timeout processing, callback handling, and dispatch paths to respect runtime admission decisions before accepting or advancing work.
  - Changed Redis gossip registration to treat Redis as an optional runtime dependency while keeping the primary database as the critical dependency.
  - Increased orchestration branch coverage above 99% with focused unit coverage for runtime disaster recovery, callback decision branches, and Control Plane retry/timeout policy builders.

- ### Fixed

  - Fixed multi-instance recovery gaps where timeouts, callbacks, startup projection, and reconciliation could advance work while the runtime should be closed or recovering.

------

## [v5.0.0] - 2026-10-06

- ### Added

  - Added compensation on-error policy capture for compensating tasks, allowing compensation steps to stop or continue without enabling nested compensation from compensation.

- ### Changed

  - Changed trigger compensation ButterMorph contexts to expose only runtime-guaranteed inputs: the selected event trigger payload, trigger metadata, and transversal metadata. Forward task request/reply history is no longer exposed because those steps may not have executed when trigger compensation runs.
  - Changed task and trigger compensation editing so execution conditions and transformations open ButterMorph directly instead of showing unused source selectors or raw DSL text boxes.
  - Changed trigger compensation editing to use a dedicated tab with the full compensating task configuration surface, including timeout policy, retry policy, and on-error policy.
  - Changed Control Plane catalog pages to use fixed-size responsive cards with infinite scroll instead of manual pagination controls, reducing blank space and card resizing across orchestration, domain, metadata, environment, runtime node, team, artifact, and release lists.
  - Changed Distribution artifacts and releases to use orchestration-first card views, with artifacts/releases shown as card detail lists after selecting an orchestration.
  - Changed release details so runtime-node status and push actions live in the details dialog instead of expanding inside the release card.
  - Changed the theme mode switcher into a single icon-and-text button across the shared shell, Control Plane areas, and Runtime WebUI.

- ### Fixed

  - Fixed WebUI registration and compensation editing flows so ButterMorph designer contexts continue to resolve after the compensation UI changes.
  - Fixed release and artifact detail layouts so they follow the same card pattern as the rest of the Control Plane UI.

------

## [v4.2.0] - 2026-10-02

- ### Added

  - Added extension-ready orchestration artifacts with schema versioning, required capability declarations, required bundle declarations, and migration of legacy artifacts to the current schema at runtime.
  - Added runtime execution policies with environment, runtime-node, orchestration, stage, and task overrides, plus runtime node capability checks and resolved execution policy snapshots on attempts and dispatches.
  - Added sandbox provider abstractions with the current `built-in-local` provider preserving existing in-process dispatch behavior while leaving the runtime ready for isolated providers such as Kubernetes-backed workers.
  - Added public runtime sandbox provider registration so hosts can plug external execution adapters without depending on runtime internals.
  - Added runtime extension package activation tracking with in-memory and Entity Framework repositories, including SQL Server sample migrations for durable `RuntimeExtensionPackages` storage.
  - Added a MongoDB EF provider regression test for the runtime extension package model used by the Mongo runtime sample.

- ### Changed

  - Changed runtime dispatch to resolve execution policy before dispatch and route work through the selected execution provider while keeping the default behavior compatible with existing messaging tasks.
  - Changed runtime artifact compatibility validation to reject external bundles/capabilities unless the runtime node has the matching activated package and manifest capability.
  - Changed runtime sample hosts to register Azure Service Bus only when a connection string is configured, so local storage and WebUI smoke tests can run with the default empty sample configuration.

------

## [v4.1.0] - 2026-10-02

- ### Added

  - Added recoverable runtime lifecycle support with `DeadLettered` and `Aborted` instance statuses, plus Runtime API endpoints to replay recoverable instances from the failed task/stage or abort them after operator review.
  - Added trigger compensation definitions so event triggers can participate in the compensation flow, including validation, artifact snapshots, design persistence, Runtime dispatch, and WebUI capture.
  - Added ButterMorph designer support for compensation execution conditions and transformations on tasks and triggers, with context sources for trigger payload, metadata, forward task requests/replies, and previous compensation replies available at the point of compensation.
  - Added stage enablement to design storage, artifacts, runtime execution, and recovery so disabled stages are skipped consistently after deployment.
  - Added Runtime compensation dispatch through the task adapter abstraction so compensation uses the same transport-agnostic path as initial dispatch and retry.
  - Added SQL Server sample migrations for trigger compensation and stage enablement.

- ### Changed

  - Changed exhausted retry and timeout handling to move recoverable orchestration instances into `DeadLettered` instead of treating every exhausted failure as a final unrecoverable failure.
  - Changed retry semantics so configured retries require explicit `RetryableErrorCodes`; when no retry codes are configured, the runtime does not retry the failure.
  - Updated Mongo Runtime sample assembly naming to avoid Windows path-length failures while keeping the original namespace.

- ### Fixed

  - Fixed late task success callbacks after a timeout/retry/dead-letter transition so idempotent downstream systems can still report the successful attempt without creating a duplicate saga or corrupting the dead-lettered instance state.
  - Fixed compensation request dispatch so execution conditions and transformations run before publishing the compensating command payload.
  - Fixed Runtime artifact compatibility validation to include trigger compensation.

------

## [v4.0.4] - 2026-10-01

- ### Added

  - Added Pigeon service builder callbacks to the Runtime and Client Pigeon adapters so hosts can configure the full Pigeon surface, including JSON serializer options such as `JsonSerializerOptions.PropertyNamingPolicy`.
  - Added runtime task adapter resolution for dispatch, retry, compensation, and artifact compatibility validation, with Messaging registered as the default adapter.

- ### Fixed

  - Fixed runtime trigger promotion so Mule durable action retries and trigger idempotency metadata reuse the already-promoted orchestration instance instead of creating duplicate saga instances after partial start failures or action re-execution, with Entity Framework storage persisting the start idempotency key.
  - Fixed runtime retry dispatch so it is transport-agnostic, uses the same adapter path as initial dispatch, and no longer assumes every retryable task is a messaging task.
  - Fixed retry policy semantics so retries only occur for explicitly configured `RetryableErrorCodes`; empty retry-code lists do not retry, and `IsRetryableCandidate = false` suppresses retry even when the error code matches.

------

## [v4.0.3] - 2026-10-01

- ### Added

  - Added first-class Data Protection configuration hooks to Control Plane and Runtime Entity Framework storage adapters so hosts can set stable application names or replace/harden the key storage used for distribution credentials.
  - Added Entity Framework-backed Data Protection key storage for Control Plane and Runtime distribution secrets, including sample SQL Server migrations for `Distribution.DataProtectionKeys` and `Runtime.DataProtectionKeys`.

- ### Fixed

  - Fixed Control Plane to Runtime and Runtime to Control Plane authentication so durable distribution credentials no longer depend on an ephemeral host key ring after restarts, rollouts, or multi-pod deployments.
  - Improved missing Data Protection key errors to explain that runtime/design credentials cannot be decrypted and must be reimported or backed by persistent key storage.

------

## [v4.0.2] - 2026-10-01

- ### Fixed

  - Added EF Core event store `EventId` property mapping customization so hosts can opt into provider-specific storage such as `binary(16)` without changing public string envelopes.

------

## [v4.0.1] - 2026-09-30

- ### Fixed

  - Fixed Control Plane topic capture so broker topics are treated as external addresses and can use host/provider naming such as dashes, underscores, dots, and uppercase characters.
  - Fixed orchestration key validation messages and UI pre-validation so design keys, metadata descriptors, domains, teams, environments, runtime nodes, and design nodes are no longer forced to lowercase.
  - Added focused validator and WebUI PageModel coverage for event topics, task messaging topics, compensation topics, and internal orchestration keys.

------

## [v4.0.0] - 2026-09-29

- ### Added

  - Added `IEventIdFactory` and `EventIdFactoryContext` to Event Sourcing so hosts can choose the identifier format used for persisted event envelopes.
  - Added `UlidEventIdFactory` as the default Event Sourcing event id generator.
  - Added Event Sourcing tests covering default ULID ids, host-provided event id factories, empty id rejection, and EF Core persistence of custom string ids across `net9.0` and `net10.0`.

- ### Changed

  - Changed Event Sourcing envelope `EventId` from `Guid` to `string` so event id type and format are host-owned instead of hardcoded by Krackend.
  - Changed the EF Core event store record mapping to persist `EventId` as required text.
  - Updated Event Sourcing testing helpers to generate ULID ids by default and expose string event ids consistently with runtime envelopes.

------

## [v3.0.0] - 2026-09-29

- ### Changed

  - Changed orchestration metadata propagation to publish flat metadata entries on command dispatches instead of duplicating them inside the reserved propagation envelope.
  - Changed the canonical trigger metadata key from `trigger_metadata` to `Krackend.Sagas.Orchestrations.Trigger.Metadata` so trigger context is namespaced consistently with the rest of the orchestration runtime metadata.
  - Updated runtime dispatch, retry, diagnostics, Pigeon messaging, and Spider deferred flows to preserve object-valued metadata without re-wrapping it in transport-specific payloads.

- ### Fixed

  - Fixed runtime dispatch metadata snapshots so diagnostics show the propagated trigger, audit, security, and message metadata exactly as downstream services receive it.
  - Preserved backward compatibility for existing messages that still provide the legacy `trigger_metadata` key.
  - Added runtime and messaging coverage for flat metadata propagation, legacy trigger metadata fallback, ButterMorph trigger metadata source naming, and runtime diagnostics.

------

## [v2.3.3] - 2026-09-27

- ### Added

  - Added transport-agnostic orchestration propagation metadata so trigger metadata can be captured, persisted on orchestration instances, and propagated through command dispatches without changing business payloads.
  - Added runtime and client metadata accessors plus real messaging test coverage to verify propagation metadata reaches downstream services across `net9.0` and `net10.0`.

- ### Changed

  - Updated Pigeon messaging packages to `4.0.1`.
  - Updated Pigeon runtime and client interceptors to read and publish orchestration propagation metadata through transport metadata, including object-valued metadata and the reserved Krackend propagation envelope.
  - Updated Spider deferred orchestration flow to restore propagation metadata from SquirrelBox inbox entries before reporting orchestration results.

- ### Fixed

  - Fixed Spider orchestration callbacks for deferred SquirrelBox consumers by restoring orchestration metadata from the inbox entry before reporting success or failure.
  - Fixed orchestration failure reporting so consumers with a valid backchannel report the failure to the runtime without triggering duplicate local deferred retries, while non-orchestrated consumers continue to surface business exceptions normally.
  - Added integration coverage for deferred metadata restoration and failure callback behavior across `net9.0` and `net10.0`.

------

## [v2.3.2] - 2026-09-18

- ### Added

  - Added MongoDB-backed Control Plane and Runtime sample hosts that configure `MongoDB.EntityFrameworkCore` as the host-owned EF Core provider.

- ### Changed

  - Made Control Plane definition tags and Runtime nullable `Id` mappings compatible with non-SQL EF Core providers.
  - Changed Mule intake buffering to enqueue trigger and backchannel work through `IMuleClient`, preserving Mule/FastLane deduplication and notification behavior.

- ### Fixed

  - Fixed the real messaging parallel retry race where a backchannel callback could be lost when intake work bypassed Mule client enqueue semantics.

------

## [v2.3.1] - 2026-09-18

- ### Fixed

  - Fixed orchestration messaging metadata isolation so concurrent callbacks keep their own backchannel and execution result metadata.
  - Stabilized real infrastructure orchestration E2E test execution for parallel messaging retries across `net9.0` and `net10.0`.

------

## [v2.3.0] - 2026-09-18

- ### Added

  - Added provider-agnostic `Krackend.Sagas.Orchestrations.Security` and `Krackend.Sagas.Orchestrations.Security.Storage.EntityFramework` packages for orchestration authorization with subjects, roles, direct permissions, external group role mappings, bootstrap administrators, ASP.NET Core policies, EF storage, and optional administration endpoints.
  - Added granular authorization options to the Control Plane and Runtime REST API packages so hosts can protect read, write, release, runtime management, and artifact apply operations independently.
  - Added host-level Entity Framework model customization hooks for Control Plane, Runtime, and Security storage adapters.
  - Added unit and integration coverage for subject resolution, bootstrap admin sync, direct permission assignments, direct role assignments, external group role assignments, wildcard admin access, scoped denial, and ASP.NET Core policy behavior.
  - Added architecture tests that guard the generic Entity Framework storage packages from choosing a concrete database provider or embedding provider-specific SQL.

- ### Changed

  - Made orchestration and security Entity Framework storage packages provider-agnostic by moving SQL Server package references, SQL Server column types, filtered indexes, and provider-specific duplicate handling out of the reusable storage adapters.
  - Updated sample hosts so SQL Server-specific mappings and filtered indexes live in the host projects and design-time factories, matching the host-owned provider model.
  - Moved runtime diagnostics contracts and reader from Runtime WebUI into Runtime core so WebUI and REST API remain sibling entry points over shared runtime services.
  - Updated Control Plane REST API actor resolution to prefer the authenticated principal when one exists while preserving the previous request-body fallback for unauthenticated compatibility scenarios.

------

## [v2.2.0] - 2026-09-17

- ### Added

  - Added optional `Krackend.Sagas.Orchestrations.ControlPlane.Api` and `Krackend.Sagas.Orchestrations.Runtime.Api` packages for mounting REST endpoints over existing Control Plane and Runtime services.
  - Added endpoint-level tests that validate REST route mapping, service delegation, runtime artifact standup signaling, ingress reads, and runtime design node reads across `net9.0` and `net10.0`.

------

## [v2.1.0] - 2026-09-17

- ### Added

  - Added KnOwl Control Plane command catalog resolution for exact and latest deployed command contracts, including request and reply contract artifacts.
  - Added design-time command schema bindings so orchestration tasks can reference a KnOwl command once and resolve request and response payload contracts separately.
  - Added schema context snapshot resolution before opening orchestration transform and validation contexts, keeping ButterMorph inputs aligned with the latest deployed KnOwl contracts.

- ### Changed

  - Updated the KnOwl schema registry adapter to consume the command request/reply catalog shape exposed by KnOwl `1.0.3`.
  - Changed orchestration artifact generation to expand command bindings into command request and command response snapshots while keeping published artifacts self-contained.
  - Updated orchestration stage design UI labels to expose command-level schema bindings without forcing users to pick request and response contracts independently.

- ### Fixed

  - Fixed command response schema resolution for orchestration artifacts and designer schema contexts.
  - Fixed KnOwl catalog path handling for deployed event and command contracts.
  - Fixed central package version alignment for EF Core and dependency injection packages across `net9.0` and `net10.0` builds.
  - Hardened runtime and schema registry test coverage around command request/reply resolution and versioned messaging orchestration scenarios.

------

## [v2.0.1] - 2026-09-15

- ### Added

  - Added `Krackend.Sagas.Orchestrations.SchemaRegistry.KnOwl`, a KnOwl Control Plane schema registry adapter for resolving deployed ButterMorph event and command contracts.
  - Added HTTP catalog resolution for KnOwl deployed contract artifacts by exact version and latest deployed version.
  - Added schema registry configuration wiring to the Control Plane sample host.

- ### Changed

  - Replaced the placeholder Atlas schema registry package with the KnOwl Control Plane adapter.
  - Enriched design and artifact schema snapshots with contract identity, source artifact id, resolver name, schema payload, and content hash so published orchestration artifacts remain self-contained.
  - Made the designer default schema registry provider key configurable through Control Plane WebUI options.

- ### Fixed

  - Fixed schema snapshot reuse so existing legacy snapshots remain usable while newly resolved snapshots are compared against their contract identity.
  - Fixed schema snapshot projection between Design storage, publish-time resolution, generated artifacts, and the transformation context payload.

------

## [v2.0.0] - 2026-09-14

- ### Added

  - Added NuGet package metadata for all source libraries, including runtime, client, control-plane, storage, messaging, buffering, schema-registry, and WebUI modules.
  - Added XML documentation generation for source packages and summaries for public runtime and adapter APIs introduced by the orchestration work.
  - Added a unified `Build and Release` workflow with `.release` marker validation, release branch/tag creation, GitHub release notes, NuGet packing, and trusted publishing.
  - Added package publication coverage for `Krackend.EventSourcing.Projections` and the current Krackend saga orchestration package layout.

- ### Changed

  - Changed package generation to run through explicit `dotnet pack` instead of package-on-build.
  - Updated the README package list and orchestration setup guidance to the current ControlPlane, Runtime, Client, adapter, schema registry, and WebUI package structure.

------

## [v1.2.1] - 2026-08-10

- ### Fixed

  - Corrected the event sourcing testing release surface to keep DI-friendly testing adapter APIs in `Krackend.EventSourcing.Testing` and avoid publishing a separate `Krackend.Testing` package.

------

## [v1.2.0] - 2026-08-09

- ### Added

  - Added DI-friendly in-memory event store and adapter services to `Krackend.EventSourcing.Testing` for external test host integrations.
  - Added event sourcing test assertions for stream existence, event type, event order, stream version, metadata, and serialized payload.
  - Added expected-version behavior and concurrency failure simulation to the event sourcing testing adapter.

------

## [v1.1.0] - 2026-08-06

- ### Added

  - Added `IRawEventStore` and `RawEventData` for appending raw JSON events without CLR event types.
  - Added raw append support to the in-memory and EF Core event stores.
  - Added dependency injection registration and tests for centralized raw event store scenarios.
  - Added a centralized raw event store sample using SQLite.

------

## [v1.0.0] - 2026-07-29

- ### Added

  - Added modular EventSourcing packages: Abstractions, Core, EntityFrameworkCore, Analyzers, and Testing.
  - Added event and state schema versioning with `EventSchemaAttribute`, `StateSchemaAttribute`, and `SemanticVersion`.
  - Added paged stream reads, expected version append modes, EF Core stores, snapshots, snapshot candidates, and diagnostic exceptions.
  - Added `IInitialStateFactory<TState>` support for application services, state rehydration, and snapshot processing.
  - Added automatic discovery of `IInitialStateFactory<TState>`, event schemas, state schemas, deciders, reducers, and stream resolvers.
  - Added `EventStreamAttribute` for declaring command stream names without custom stream resolver classes.
  - Added `IStateSchemaRegistry` with duplicate state schema detection.
  - Added Roslyn analyzers for duplicate event/state schemas and reducers or initial state factories using types without schemas.
  - Added `Krackend.EventSourcing.Testing` with helpers for stream envelopes, reducers, deciders, and test initial state factories.

------

## [v0.0.10] - 2025-08-11

Preview Version

- ### Added

  - 🎉 Preview Version: Add PublishOnSuccess extension method.

------

## [v0.0.9] - 2025-08-11

Preview Version

- ### Fixed

  - 🐛 Fix orchestrator operations.

------

## [v0.0.8] - 2025-08-11

Preview Version

- ### Fixed

  - 🐛 Fix roadmap building.

------

## [v0.0.7] - 2025-08-11

Preview Version

- ### Fixed

  - 🐛 Fix controller dependency injection.

------

## [v0.0.6] - 2025-08-11

Preview Version

- ### Fixed

  - 🐛 Fix roadmap creation.

------

## [v0.0.5] - 2025-08-11

Preview Version

- ### Fixed

  - 🐛 Fix payload request type for orchestration consumers.

------

## [v0.0.4] - 2025-08-11

Preview Version

- ### Fixed

  - 🐛 Fix dispatch action.

------

## [v0.0.3] - 2025-08-11

Preview Version

- ### Fixed

  - 🐛 Fix stage builder.

------

## [v0.0.2] - 2025-08-10

Preview Version

- ### Added

  - 🎉 Preview Version: Add orchestration controller services.

------

## [v0.0.1] - 2025-07-22

Preview Version

### Fixed

- 🐛 Change Forward extension method to ForwardSuccess
- 🐛 Fix default transform payload

------

## [v0.0.0] - 2025-07-21

Preview Version

### Added

- 🎉 Preview Version: Add orchestration working services and pipelines.
