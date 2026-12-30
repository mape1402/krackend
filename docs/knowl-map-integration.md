# KnOwl map integration

The orchestration designer can link a schema to an exact event, command or API operation in KnOwl. A selection records its inventory version ID, key, version, owner team, bounded context and optional service. An API selection also records its explicitly declared request command.

## Configure the provider

Register `AddKrackendKnOwlSchemaRegistry` with the KnOwl control-plane base URI. The map client uses the same HTTP request configurator as the contract catalog, including the host's authentication settings. The designer requires exactly one map lookup provider. Missing or multiple providers prevent linked schemas from passing validation.

The map endpoint accepts an exact kind, key, version and owner team. A missing version returns 404. Ambiguous ownership, orphaned relationships and conflicting identities prevent a selection. Keys are escaped when constructing HTTP requests. A service that produces or consumes a contract does not become its owner through that relationship.

## Select and preserve a link

Use the inventory panel in an event, messaging or HTTP node editor. Enter the exact version and owner team before selecting a link. HTTP nodes require an API operation with an explicit request command matching the configured request schema.

The graph contracts panel lists normalization inputs and outputs, switch options, join payloads, and callable request and result contracts. Choose the payload role and owner team for each location. Callable ports require the corresponding command request or response role. The server resolves each submitted selection against KnOwl. Editing one location leaves other ports with a reused schema ID intact.

Draft storage, artifact export and package import preserve links. Removing a graph link clears the cached schema so it can be resolved again. Drafts without inventory links retain their existing behavior.

## Validate before Review

The snapshot builder reloads ownership for every linked schema, including cached graph schemas and both sides of a messaging command. Identity or ownership drift requires relinking. A linked schema snapshot must match its configured key, version, payload role and provider. A failed graph lookup leaves the graph's previously published collections intact.

Linked HTTP tasks and HTTP compensations freeze the API operation's declared request command, even when runtime payload validation is disabled. A missing contract, another version or an incorrect payload role prevents publication. HTTP tasks without inventory links retain their existing behavior.

Child call validation requires matching inventory links in the parent command and the child's callable contract. The existing child version, checksum, schema and caller authorization checks also apply.

Graph Review runs the production snapshot builder, inventory revalidation, graph payload compatibility checks and child call policy before creating a pending deployment. Missing inventory, ambiguous providers, ownership or version drift, incorrect payload roles and mismatched child links reject the request before a review is stored. The integration branch follows the EC-207 graph implementation and must be integrated after that prerequisite.

## Run focused verification

Run the orchestration test project with the repository's .NET 10 SDK and filter for `GraphInventoryTests`, `BackendMap`, `OrchestrationSchemaBindingSnapshotResolverTests`, `OrchestrationArtifactPayloadFactoryTests` and `OrchestrationVersionPackageServiceTests`. `BackendMapReviewIntegrationTests` drives the production snapshot builder, resolver, DSL validation and Review handler with repository adapters to exercise linked parent/child review and its rejection paths. The JavaScript test suite includes `orchestration-backend-map.test.cjs`.

Graph tests cover cached ownership changes, payload roles, stale edits, reused schema IDs and atomic graph updates. Catalog tests cover missing, orphaned and ambiguous inventory, HTTP failures and incorrect response identities. Package tests cover preserving links across export and import.

## Read observed child lineage

Hosts can register `AddKrackendKnOwlRuntimeLineage` after configuring the existing KnOwl client and runtime repositories. Map `MapKrackendKnOwlRuntimeLineage(runtimeReadPolicy)` with the host's runtime read policy to expose `GET /api/v1/runtime/instances/{instanceId}/backend-map`. Supply the exact `parentOwnerTeam` and `childOwnerTeam` query values.

The reader uses the persisted parent command and both frozen runtime artifacts. It verifies the start key, declared call, pinned child version and checksum, callable entry and allowed caller before resolving either inventory version. A shared correlation ID supplies no parent identity. Unlinked children, missing references and inconsistent pins have explicit report statuses. Only a verified reference produces a child-call observation for comparison with KnOwl. No runtime state or designed relationship is changed.

The report includes its explicit observations and matching or drift results. The KnOwl map page can compare an exported array of these observations and show unknown source or target versions, undeclared relationships and unlinked children. An empty observation array reports that no observations were supplied.
