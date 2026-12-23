# Runtime deployment actor migration

The runtime deployment-history model already records optional `AppliedBy` and
`PromotedBy` actors, each limited to 256 characters. The sample SQL Server host
was missing the corresponding migration and model snapshot. As a result,
migration to the latest version failed with `PendingModelChangesWarning` in
the full EC-116 checkpoint CI, despite successful restore and compilation.

`AddRuntimeDeploymentActors` adds the two nullable `nvarchar(256)` columns to
`Runtime.RuntimeArtifactDeploymentHistory`. Existing history remains valid
without inventing legacy actor provenance. Its generated target model and the
current snapshot now match the existing runtime model; no model warning is
suppressed and no existing migration is rewritten.

The regression checks the sample snapshot against the configured SQL Server
model without connecting to a database. The existing real SQL Server test
also upgrades to the latest migration, rolls back, upgrades again and checks
statistics/backfill and concurrency behavior. These source checks do not
apply a migration to an installed host or qualify the remaining EC-116 scope.

Rolling this migration back drops the two actor columns and their values.
Preserve or export any recorded actor data before an authorized host rollback.
The history rows and other columns remain. This source change does not perform
an installed migration, rollback, release or deployment.
