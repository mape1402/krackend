# Trigger graph qualification

EC-207 is under qualification. Production Review and migration still reject graph artifacts. Test fixtures select the candidate migrator inside their own service provider. Existing linear versions retain their original scheduler and compensation rules.

## Read a path

In the version designer, open **Trigger paths**. Each event binding or callable command has its own entry. Shared nodes show where paths can converge. The legacy roadmap order does not determine the next task.

A stage opens once. Its selected tasks require the stage to be open and their incoming prerequisites to be complete. A stage closes after all selected children settle. For example, a stage-to-child connection releases the child on stage entry. A connection between stages waits for the source stage to close. Declare a success or failure terminal for every leaf.

A normalization gate selects one input mapping by frozen schema identity. A switch evaluates its conditions against the current token. Zero or multiple matches fail the gate. The instance records the selected option and excluded ports. The deployed artifact remains immutable.

| Join mode | Readiness | Forwarded value |
| --- | --- | --- |
| Exclusive | Exactly one active source | The selected source |
| AllActive | Every active source has completed | The explicitly designated source |

All active values must validate against the same frozen canonical contract. Insert a normalization gate on each incompatible input. Callback order never selects the winning payload.

## Inspect an instance

Open **Data** in the runtime instance detail page. **Executed trigger path** shows the initiating binding and the journal in receipt order. Expand a switch to see excluded ports. Ports without a receipt may still be waiting on prerequisites. The view does not infer execution from the latest design or display business values in the trace. The original event is retained in the trigger payload section.

A completed task contributes one undo step when configured. The engine validates the task rows against the pinned artifact and receipts before dispatching undo work. It fences outstanding child starts, reverses completed work by receipt sequence and finally compensates the initiating binding with its original payload. A pending child cancellation keeps parent compensation pending until confirmation.

## Linked commands

A child exposes a command entry with frozen request and result bindings and allowed caller definitions. A parent references the child definition, version ID, semantic version, checksum and entry ID. The local executor reuses the same child start key for retries. A service-owned domain event must come from its owner.

Review needs an IOrchestrationCallPolicy implementation from the host. It checks permission before loading each child, rejects definition cycles and defaults to five call edges. A missing policy denies calls. The candidate executor supports waiting for a callback. Detached calls, independently forced child compensation and cross-node delivery still require qualification. Use a single active success terminal for a callable result.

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

The focused tests exercise the engine, SQLite receipt recovery, ButterMorph and local parent/child instances. Remote commands use a recording dispatcher. Separate tests cover deferred compensation acknowledgement and recovery. These checks do not establish cross-node delivery or browser behavior.
