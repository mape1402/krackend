# Trigger graphs and linked orchestrations

Graph artifacts use the production Review validator and runtime migrator. Existing linear versions retain their original scheduler and compensation rules. The deployed graph contains a frozen port plan for every enabled event or callable entry. Review rejects unreachable nodes, cycles, incomplete plans, incompatible contracts and ambiguous convergence.

Each graph artifact declares the reserved `krackend.trigger-graph/orchestration.trigger-graph` capability at version `1.0.0`. Runtime compatibility validation requires that exact contract and an `IOrchestrationSchemaSnapshotValidator` implementation. Register `AddKrackendOrchestrationsRuntimeButterMorph()` for the built-in DSL and frozen schema support. Older runtimes reject the unknown capability instead of silently executing the graph as a linear workflow.

## Read a path

In the version designer, open **Trigger paths**. Each event binding or callable command has its own entry. Shared nodes show where paths can converge. The legacy roadmap order does not determine the next task.

A stage opens once. Its selected tasks require the stage to be open and their incoming prerequisites to be complete. A stage closes after all selected children settle. For example, a stage-to-child connection releases the child on stage entry. A connection between stages waits for the source stage to close. Declare a success or failure terminal for every leaf.

A normalization gate selects one input mapping by frozen schema identity. A trigger still creates an instance when normalization fails. The failed gate and instance enter path compensation. A switch evaluates its conditions against the current token. Zero or multiple matches fail the gate. The instance records the selected option and excluded ports. The deployed artifact remains immutable.

Frozen numeric contracts preserve JSON Schema decimal semantics at gate input and output. Bounds compare exact decimal values, including exponent spellings and integers beyond machine precision. An `integer` accepts `5`, `5.0` and `5e0`, while rejecting `5.5`. Validation does not alter the business payload.

| Join mode | Readiness | Forwarded value |
| --- | --- | --- |
| Exclusive | Exactly one active source | The selected source |
| AllActive | Every active source has completed | The explicitly designated source |

All active values must validate against the same frozen canonical contract. Insert a normalization gate on each incompatible input. Callback order never selects the winning payload.

Graph alternatives use switch nodes and explicit edges. Review rejects legacy stage/task conditions, branch rules, task parallel groups, continue-on-error and ordinary fire-and-forget tasks on selected graph paths. Parallel graph branches may execute concurrently. Detached linked calls use the explicit acknowledgement contract below. These constraints apply to graph paths and do not change linear artifacts.

## Inspect an instance

Open **Data** in the runtime instance detail page. **Executed trigger path** shows the initiating binding and the journal in receipt order. Expand a switch to see excluded ports. Ports without a receipt may still be waiting on prerequisites. The view does not infer execution from the latest design or display business values in the trace. The original event is retained in the trigger payload section.

A completed task contributes one undo step when configured. The engine validates the task rows against the pinned artifact and receipts before dispatching undo work. It fences outstanding child starts, reverses completed work by receipt sequence and finally compensates the initiating binding with its original payload. A pending child cancellation keeps parent compensation pending until confirmation.

## Linked commands

A child exposes a command entry with frozen request and result bindings and allowed caller definitions. A parent references the child definition, version ID, semantic version, checksum and entry ID. The local executor reuses the same child start key for retries. A service-owned domain event must come from its owner.

Review needs an IOrchestrationCallPolicy implementation from the host. It checks permission before loading each child, rejects definition cycles and defaults to five call edges. A missing policy denies calls. Runtime starts also enforce Runtime:LinkedOrchestrations:MaximumDepth, which defaults to five. Each child retains the pinned ancestor identities with its original input. Changed parent references and repeated definitions are rejected before promotion. A waited call completes only after the child result has committed through the parent callback. Child promotion commits with the parent mutation, and child execution runs after the parent lease is released. A lost acknowledgement or callback leaves the durable dispatch pending for replay.

A callable must produce one active success terminal. Review and runtime migration reject parallel success leaves before deployment. Mutually exclusive switch alternatives may each return the declared result contract. Parallel work must converge through a canonical join before returning one result.

A detached call sets `WaitForCompletion=false`, uses a fire-and-forget task and declares `DetachedChildPolicy.Cascade` or `LeaveRunning`. Internally it still waits for durable child acceptance. Acceptance completes the call node with the prepared request as its output, so its request and response bindings must have the same frozen schema identity. Later child failure does not change a completed parent. Parent path compensation cancels a detached child only under `Cascade`.

A failed linked child does not independently compensate by default. Parent cascade authorizes child undo. For an operator override, configure the separate `ForceChildCompensationPolicy` and POST a nonempty `Reason` to `/api/v1/runtime/instances/{instanceId}/force-child-compensation`. The authenticated principal supplies the actor. The operation records a `ChildCompensationForced` transition containing actor, reason, parent and time under the child lease. The endpoint denies access when its policy is unset.

### Cross-node execution

Runtime nodes in one coordinated state-store realm can route children over authenticated HTTP. Both nodes must use the same runtime database, artifacts and distributed lease store. Separate, isolated runtime databases require a host-provided endpoint protocol and are outside this routing implementation.

Set `Runtime:LinkedOrchestrations:NodeKey` on each deployment and configure trusted node keys under `Runtime:LinkedOrchestrations:Nodes`. Values are complete command endpoint addresses, for example `https://child-runtime/api/v1/runtime/linked-commands`. Register `ILinkedOrchestrationRouteSelector` to choose a configured key. The first choice is persisted and reused for retries and compensation. A call must set `AllowCrossNode=true` to leave its local node. No address is read from a business payload.

Configure credentials or a delegating handler through the named HTTP client `Krackend.LinkedOrchestrations`. On the receiving API configure `LinkedCallsPolicy`, authentication and authorization middleware. An unset policy denies access. The receiver verifies the addressed node, pinned parent/child, current task attempt and prepared request against shared durable state before promotion. Normal runtime intake admission still applies. A temporarily closed receiver returns 503 and retains the dispatch for replay.

## Verify

Use .NET 10 and the repository verification script from the repository root. Run the test stage in a fresh output directory. The full suite uses Docker for infrastructure tests.

```sh
python3 -B -m unittest discover -s eng/tests -v
python3 eng/verify.py restore
python3 eng/verify.py build
python3 eng/verify.py analyzers
python3 eng/verify.py test
```

For a focused run after the Release build, use the following command.

```sh
dotnet test tests/Krackend.Sagas.Orchestrations.Tests -c Release --no-build --filter 'FullyQualifiedName~TriggerPortRuntimeTests|FullyQualifiedName~TriggerPathFormTests|FullyQualifiedName~OrchestrationCallReviewTests|FullyQualifiedName~TriggerPayloadReviewTests|FullyQualifiedName~TriggerBindingSnapshotTests'
```

The focused tests exercise the production migrator, engine, SQLite receipt recovery, ButterMorph and linked parent/child instances. Worker commands use a recording transport. The cross-node tests run an ASP.NET TestServer receiver and a separate source provider with separate SQLite contexts over shared durable state. The fixture drives outbox recovery explicitly instead of starting the runtime background services. It covers authorized success, child failure and cascade, denied routing and independently authorized operator compensation. Recovery tests include scope replacement, lost start acknowledgements and results lost before parent commit. Designer and inspector tests verify projected path and trace data. These automated checks do not replace a browser smoke test or a deployment-specific authentication test.
