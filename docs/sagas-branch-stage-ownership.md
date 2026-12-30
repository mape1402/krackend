# Persisted task-origin branch ownership

Task-origin branch Create and Update obtain the owning stage from the persisted
task before writing the branch. A missing task fails before mutation. Stage-origin
branches retain their existing owner contract.

Branch membership and stage-detail hydration use the same query. For a task
origin, its existing task determines the stage even when the branch's stored
owner is empty or stale. Reads do not rewrite those rows. A missing task does
not receive an invented owner or a data repair.

This extracts the production correction from upstream commit
`b1cd362fe7fe3b19c010e9e429440ad353fd0b38`, authored by Elisa. Its two production
files are retained byte for byte. The original nine cases remain and run against
both EF InMemory and an isolated in-memory SQLite database. An additional case
checks dangling task origins without deleting or repairing the original row.
Independent reader contexts verify persisted values and cross-stage isolation.

Native CI retains the twenty focused outcomes as TRX before running the complete
original solution pipeline. SQLite verifies relational query translation; it does
not establish SQL Server/MySQL deployment acceptance or shared-environment UAT.
Historical EC-132 review and probe evidence remains historical; a split candidate
requires its own exact-head review and current native qualification.
