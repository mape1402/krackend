# Control Plane status attribution

Teams and orchestration definitions have nullable `StatusChangedBy` and
`StatusChangedOnUtc` fields for the latest explicit status transition. These are
separate from ordinary edit metadata; they do not claim a complete event history.
Legacy rows remain unknown. No historical account or timestamp is backfilled.

`StatusChangeAudit` requires a nonblank actor of at most 128 characters without
control characters and an explicitly UTC timestamp. It does not authenticate the
caller. Application boundaries must resolve the principal and retain their own
authorization policies before using it.

The audited repository overload changes the active flag and attribution in one
conditional relational update. A request for the already-current status does not
replace the actor/time of the prior transition. Unsupported custom providers fail
before mutation through the default interface contract; the EF implementation
requires a relational provider with atomic update support. Translation/provider
failures propagate without falling back to an unaudited write. Provider/runtime
qualification is still required before host adoption.

Existing unaudited repository operations remain legacy entry points. A real
transition through them clears the old actor rather than crediting it to the new
operation; its execution time is known. Ordinary Team Upsert/definition Update
modify editable descriptive fields, not existing active flags or status provenance.
Use the dedicated state operation to change status. This also prevents an ordinary
edit using a stale DTO/tracked row from reverting another operator's status change.

## Rollout and rollback

The EF model adds four nullable columns across existing `Teams` and
`OrchestrationDefinitions`: a 128-character actor and UTC timestamp on each.
Identify and back up the actual Control Plane database, schema/provider and host
migration owner before adoption. For the default SQL Server `dbo` mapping, review
`sql/control-plane-status-audit-20261222-up.sql`; it refuses missing prerequisite
tables and adds only missing columns. Different mappings/providers require their
own reviewed host migration. `EnsureCreated` does not upgrade an existing database.

Roll out reviewed additive schema before a matched application package/image set.
Retain the new columns and audit data on an application rollback. Older binaries
do not maintain these guarantees and must not be used for audited state changes
without equivalent restrictions. No destructive rollback script is provided.

Activate/Deactivate definition commands and Team status commands require explicit
actors and invoke the audited operation with backend UTC time. Direct handler
execution validates the audit value as well as the normal command validators.
Programmatic callers omitting an actor are rejected; the optional definition
constructor parameter preserves source compilation, not permission to mutate
without attribution. Authenticated UI/REST boundaries ignore submitted actors
and resolve the first authenticated identity. Explicit anonymous hosts retain
their legacy caller-asserted api/web-ui actor semantics without claiming verified
identity. Existing host authorization policies remain required.

Catalog grids/cards and definition details display the latest status actor/time,
with explicit Not recorded values for legacy data. Text is rendered without
interpreting actor values as markup. Unsupported audited providers return safe
unavailable responses without an unaudited retry. No host migration/deployment,
external identity-provider binding, immutable package/image qualification, source
approval, QA/UAT or human acceptance is implied by these files.
