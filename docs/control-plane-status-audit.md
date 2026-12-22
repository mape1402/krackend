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

This storage foundation alone does not establish end-to-end attribution. Command
validation, authenticated UI/REST propagation and actual displayed evidence must
be wired and qualified before nominating a complete candidate for independent
review. No host migration/deployment, external identity-provider binding, immutable
package/image qualification, QA/UAT or human acceptance is implied by these files.
