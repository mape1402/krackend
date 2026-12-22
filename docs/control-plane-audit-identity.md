# Control Plane audit identity

Authenticated REST lifecycle review, abandonment, release creation and push
operations resolve their actor from the first authenticated identity on the host
principal. Claim priority is `oid`, `NameIdentifier`, `sub`, then that identity's
configured name. Claims on unauthenticated identities and submitted actor fields
cannot replace it. An authenticated actor must be nonblank, at most 128 characters
and contain no control characters. Invalid authenticated actors receive HTTP 403
before the application service is invoked; they do not fall back to a shared or
submitted identity. Release creation copies the input with the resolved
`RequestedBy`, preserving its artifact, strategy, runtime targets and notes.

Existing global and operation authorization policies remain necessary. Actor
resolution does not grant a role or authorize a release. Hosts must configure a
trusted authentication provider and enforce the intended API policies. A username
such as `hydra-admin` does not establish administrator privileges.

Explicitly anonymous host configurations preserve their legacy contract: submitted
actors are caller assertions, blank review/push actors become `api`, and blank
release creators become `web-ui`. Such values are not verified user identities.
This compatibility mode does not establish the authenticated-host audit guarantee.

Review and release application services already persist their corresponding audit
fields. HTTP tests establish the principal-to-command boundary and denial before
service calls; service/domain tests exercise the existing persistence behavior.
Team and definition state commands persist the resolved actor and backend UTC time
with the active flag through their audited provider operation. Their latest status
attribution is separate from ordinary edit metadata and appears in catalog grids,
cards and definition details, with explicit unknown values for legacy rows. The
complete Runtime retirement audit additionally requires the separately reviewed
EC-112 source, provider/schema and host cohort.

No migration or historical identity backfill is introduced here. Qualification
must bind the actual host source, package/dependency set, trusted claims and policy
configuration before QA/UAT. Synthetic TestServer principals are not proof of a
deployed Hydra or external identity-provider configuration. Reverting these changes
restores the previous submitted-actor fallback unless equivalent host restrictions
remain in place.

## Pull-only availability requests

An explicit Push request to a pull-only Runtime records a successful
`MakeAvailableForPull` release attempt with the invoking actor and UTC start/end
times. It makes the existing target available without calling Runtime, publishing
the artifact or inventing a delivered Runtime artifact ID. The actor is the
operator of this request, independently of the original release creator and
artifact author. The existing Assignments attempt history displays that actor,
action and start time. Repeated explicit requests record their own initiators
while preserving the original availability timestamp. Ordinary pending-list reads
do not invent user attempts. Existing attempt storage is reused; no schema or
delivery-package change is introduced for this path.

The explicit pull-only operation uses `IReleaseTargetRepository.MakeAvailableForPull`
to commit the target transition and initiating attempt atomically. Providers must
implement this guarantee; the default contract throws before any legacy write.
The EF implementation requires relational storage and a context without pending
changes. It updates only the target status and its first availability (database
coalescing preserves an existing timestamp), and inserts the attempt in the same
transaction. An existing transaction requires savepoint support: a failure rolls
back both writes to that savepoint, even if its caller later commits. An owned
transaction commits both or rolls back both. A concurrently activated target is
not changed back to pull availability.

Cancellation and persistence failure escape the pull-only delivery path without
independent failure-state or failure-attempt writes. Rollback uses an uncancelled
token and removes the pending attempt from tracking so a later SaveChanges cannot
replay it. No automatic retry is added after an ambiguous commit; reconcile the
identified attempt before deciding what happened. Actual host transaction/retry
configuration and provider behavior remain qualification requirements. This
source change executes no schema migration and changes no release creator,
artifact payload/checksum/publication or delivery package.
