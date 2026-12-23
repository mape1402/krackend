# Compensation task placement when links change

Saving a recovery task now derives its standalone insertion anchor from the
relations in that save. A newly linked task clears its manual insertion anchor;
removing the final link restores the requested standalone anchor. Creating and
editing use the same rule, and another task's placement remains unchanged.

Previously the save inspected the old relation set before replacing it. Adding
a link could retain a stale standalone anchor, while removing the last link
discarded the requested anchor. The regression suite demonstrates both cases
and a newly created linked task, alongside unchanged-state controls.

The existing request snapshot, parsers, authorization/draft checks, relation
construction, ordering normalization and repository operation are preserved.
Placement is assigned after the submitted relations are constructed and before
normalization/persistence. No response contract or nineteenth receipt is added.
This does not qualify whole-form clean state, target membership, order/provider
semantics, database durability, installed host behavior or QA/UAT acceptance.

Rollback reverts this specific save transition; it cannot undo already saved
definitions or external effects. Preserve original source and captured drafts.
