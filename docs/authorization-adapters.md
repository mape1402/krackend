# Optional authorization adapters (EC-143)

Krackend exposes `KrackendAuthorizationService` and the
`IKrackendAuthorizationAdapter` port in the shared Abstractions package. The
service denies unauthenticated requests and denies every request when no
adapter is registered. It returns only allow/deny, so a denied resource need
not be revealed. Krackend core has no WolfAuth package dependency. Hosts that
register this service enable the Control Plane and Runtime API action filters; a missing
adapter then denies. Existing hosts that do not register it retain their
legacy named-policy behavior during migration and must not claim the new role
enforcement. The public Runtime health summary remains public. Existing named
host policies still apply alongside the action filters.

## Host adapter

Register a host implementation before mapping the Control Plane API:

```csharp
builder.Services.AddKrackendAuthorization();
builder.Services.AddScoped<IKrackendAuthorizationAdapter, HostAuthorizationAdapter>();
builder.Services.AddKrackendControlPlaneOwnership(); // Control Plane hosts after registering team and definition repositories
```

The host adapter owns identity mapping, permission grants, resource ownership,
denial and production configuration. It should deny unknown permissions and
unknown resources without exposing resource details. Authentication alone is
not an authorization decision.

Runtime-only hosts register `AddKrackendAuthorization` or `UseWolfAuth` without
Control Plane ownership. The full `AddOrchestratorControlPlaneApplication`
composition and `UseWolfAuth` wire ownership when both are present, regardless
of registration order. Manually composed Control Plane hosts call
`AddKrackendControlPlaneOwnership` after registering the required repositories.
Protected design routes fail closed if ownership wiring is missing. The new
owner-team transfer route also requires the operation audit store and resource
reference provider, plus an authenticated actor.

Full application registration records its Control Plane composition so a later
host or WolfAuth authorization registration also installs ownership. Runtime-only
authorization keeps its independent service graph. Enable provider validation to
reject an explicitly registered ownership service with missing repositories at
startup. Manually composed API and Razor resource requests also reject incomplete
ownership before returning catalog totals, resolving a nested resource or changing
version properties. In protected mode, an unrestricted owner-team scope is produced
only by the ownership service's explicit bypass decision. Legacy hosts without the
action authorization service keep their existing behavior.

The optional identity-audit reader uses the host's WolfAuth audit store when
available. Authentication-only hosts can omit a local identity store and retain
operation-only export; the reader contributes no identity events in that mode.
This keeps Runtime-only host registration independent of Control Plane storage.

## WolfAuth adapter

Configure WolfAuth's subject resolver and evaluator in the host, then call
`builder.Services.UseWolfAuth(...)`. That optional package registers
`WolfAuthKrackendAuthorizationAdapter` unless a host adapter was registered
first. It resolves the authenticated principal through
`IWolfAuthSubjectResolver` and calls `IWolfAuthEvaluator.CanAsync` for the
requested permission. Unresolved subjects and denied WolfAuth evaluations are
denied. With the currently published WolfAuth 1.0.0 contract, direct
resource-scoped evaluator requests fail closed. Orchestration owner-team checks
instead combine an action grant with team membership resolved from WolfAuth's
external user ID. The host registers Krackend permission
keys with WolfAuth, for example inside `AddWolfAuth(wolf =>
wolf.Registry.AddKrackendPermissions())`. `KrackendPermissionCatalog` declares
view/create/edit/review/approve/reject/deploy/release/push/disable/retire. Role
templates are viewer, contributor, reviewer, operator and administrator;
registration does not grant any role. Reviewer includes approve; Contributor
does not. The API filters check action permissions before endpoint services.
The review-details, orchestration, domain and metadata pages hide denied
actions and reject direct posts. Version and stage editors hide edit controls
and use a page filter for their handlers. The ButterMorph metadata host checks
create/view/edit before loading or saving a descriptor. The Runtime WebUI
checks Razor page handlers before runtime services run; instance recovery,
artifact deployment/lifecycle and design-node controls reflect permissions.
The public health page remains a summary.

## Owner teams

An orchestration belongs to its `OwnerTeamId`. A subject owns it when its
authenticated external user ID is a member of that team. Without WolfAuth,
the default resolver uses `oid`, NameIdentifier or `sub` from the authenticated
identity; hosts must provision team members with that same external ID. With
WolfAuth, the resolver uses the resolved subject's external user ID. An action
grant alone does not grant ownership. The separate
`krackend.ownership.bypass` permission permits an explicitly granted operator
to cross owner teams after the action check; only the default administrator
role template includes it. Registration does not assign the role.

The owner-scoped repository query filters teams before counts and paging.
Unresolved subjects and unsupported owner-scoped stores return no visible
rows. Owner checks cover the orchestration catalog, top-level and nested API
routes, and the version, stage, review and orchestration designer pages.
Ordinary updates cannot change `OwnerTeamId`. The explicit transfer requires
the current owner's edit grant and an active destination team. Transfer records
before/after orchestration audit references. Member additions and removals
require `krackend.ownership.bypass` and audit the team/member resource.

## Explicit development mode

For a local fixture only, `UseDevelopmentPermissiveKrackendAuthorization`
registers an adapter that permits authenticated requests. The registration
throws outside `Development`; no production host should call it. Move from
this fixture mode to a host adapter or configured WolfAuth evaluator before
testing role and ownership enforcement. A missing adapter always denies.

## Qualification matrix

| Mode | Permission decision | Resource ownership | Current evidence |
| --- | --- | --- | --- |
| No adapter | Deny when the authorization service is registered | Deny | `MissingAdapterAndAnonymousPrincipalFailClosed` |
| Host adapter | Host decides action grants | Action grant plus owner-team membership, or explicit bypass | `HostAdapterDecisionIsUsedWhenRegistered`, `KrackendOrchestrationOwnershipServiceTests`, `ControlPlaneNestedOwnershipTests` |
| WolfAuth | Subject resolver and evaluator decide action grants | Resolved external user ID plus owner-team membership; direct typed-resource requests deny | `WolfAuthAdapterDelegatesPermissionAndRejectsUnresolvedOrResourceRequests`, `WolfAuthIdentityUsesResolvedExternalUserIdForOwnerTeams` |
| Explicit Development | Allow authenticated | Allow authenticated only in a development fixture | `PermissiveModeRequiresExplicitDevelopmentHost` |

The post-rebase focused authorization, ownership and audit suites pass locally.
Production use still requires a host-configured adapter, independent review and
the delivery gates for the consuming application.
