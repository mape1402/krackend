# Control Plane node management authorization

The runtime-node management page is a privileged administration surface. Its
catalog contains connection endpoints, client/key IDs, scopes and diagnostic
failure details, and its handlers generate/import credentials or change policy.
The page and every GET/POST handler therefore require an authenticated principal
satisfying `ConnectionManagementPolicy`. An empty policy denies access.

Configure the verified host role/claim mapping and the UI policy explicitly:
the host must already configure ASP.NET Core authentication and authorization.
The node policy does not install an authentication provider.

```csharp
services.AddAuthorization(authorization => authorization.AddPolicy(
    "ConnectionAdmin", policy => policy.RequireAuthenticatedUser().RequireRole("ConnectionAdministrator")));
services.AddOrchestratorControlPlaneWebUI(options =>
    options.ConnectionManagementPolicy = "ConnectionAdmin");
```

`ConnectionManagementPolicy` is also available on the full
`OrchestratorControlPlaneOptions` composition and the standalone
`OrchestratorDistributionWebUIOptions` module. Configuration flows to the
runtime-node page filter; it does not grant a role or create an account.

The optional Control Plane REST API requires the same additional policy for all
`/distribution/runtime-nodes` reads, changes, status/deletion, credential import
and generation, and connection validation:

```csharp
app.MapKrackendOrchestrationsControlPlaneApi(options =>
    options.Authorization.ConnectionManagementPolicy = "ConnectionAdmin");
```

The existing global policy remains required. Node reads additionally retain
`ReadPolicy`; node writes retain `ReleaseExecutePolicy`. Connection access does
not replace those permissions. Empty connection policy denies even an otherwise
authorized reader/release executor. Basic node suggestions on release forms use
their existing restricted field projection; this policy protects the complete
node administration/catalog surface rather than relying on hidden controls.

This tightens the previous signed-in/broad-read behavior. Configure and verify
ordinary and privileged identities before adopting the matched host candidate.
The example role is host-owned; an admin-looking username does not establish it.
No database migration is required. Downgrading to an older binary requires
equivalent host route restrictions because that binary lacks this page policy.

Runtime-side design-node administration is a separate surface. It must receive
matching protection before claiming the complete bidirectional node-detail
guarantee. These source changes alone do not establish a deployed Hydra policy,
identity-provider mapping, QA/UAT result or human acceptance.
