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
```

The host adapter owns identity mapping, permission grants, resource ownership,
denial and production configuration. It should deny unknown permissions and
unknown resources without exposing resource details. Authentication alone is
not an authorization decision.

## WolfAuth adapter

Configure WolfAuth's subject resolver and evaluator in the host, then call
`builder.Services.UseWolfAuth(...)`. That optional package registers
`WolfAuthKrackendAuthorizationAdapter` unless a host adapter was registered
first. It resolves the authenticated principal through
`IWolfAuthSubjectResolver` and calls `IWolfAuthEvaluator.CanAsync` for the
requested permission. Unresolved subjects and denied WolfAuth evaluations are
denied. With the currently published WolfAuth 1.0.0 contract, resource-scoped
requests fail closed; EC-142 will wire typed ownership decisions when its
WolfAuth resource contract is released. The host registers Krackend permission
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
The public health page remains a summary. The final host-mode and role matrix
remain EC-141 work.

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
rows. The current EC-142 draft covers the orchestration catalog, top-level
detail and mutations, and the orchestration Details page. Version/stage/task
routes, the remaining designer paths and audited ownership transfer are still
pending; this is not a complete resource-authorization claim.

## Explicit development mode

For a local fixture only, `UseDevelopmentPermissiveKrackendAuthorization`
registers an adapter that permits authenticated requests. The registration
throws outside `Development`; no production host should call it. Move from
this fixture mode to a host adapter or configured WolfAuth evaluator before
testing role and ownership enforcement. A missing adapter always denies.

## Qualification matrix

| Mode | Permission decision | Resource ownership | Current evidence |
| --- | --- | --- | --- |
| No adapter | Deny | Deny | Unit test |
| Host adapter | Host decides | Host decides | Unit test for permission delegation; endpoint/ownership coverage remains in EC-141/142 |
| WolfAuth | Subject resolver and evaluator decide | Deny pending EC-142 typed resource contract | Unit test for allow, unresolved subject and resource denial |
| Explicit Development | Allow authenticated | Allow authenticated only in a development fixture | Unit test rejects Production registration |

This is an adapter foundation. EC-141 will attach action decisions to API and
WebUI, and EC-142 will attach ownership filtering and mutation checks. Until
those stories pass their QA matrix, this port alone makes no production
authorization claim.
