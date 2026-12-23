# Compensation task retry code server snapshot

The independent action/wait contract in designer-compensation-task-timeout-response.md
and reconcile controls/delay, activation, group membership, target identities and
messaging schema controls bring
the current client requirement to seventeen receipts. The retry-code receipt
remains server-only and is not included in that requirement.

Timeout mode/failure selection is now independently qualified by
designer-compensation-task-timeout-behavior.md. The combined client requires nine
receipts at that checkpoint, now seventeen with action/wait, reconcile controls/delay,
activation, group membership, target identities and schema controls; the retry-code consumer
gate remains unfinished.

The current client additionally requires the independent timeout-duration receipt
in designer-compensation-task-timeout-duration.md. That receipt does not add
the retry-code consumer gate described below.

SaveCompensationTask additionally returns retryCodesApplied with contract
compensation-task-retry-codes-v1. Its six members bind actual task, stage and
plan-version identities and built policy presence to a copied array of the built
RetryableErrorCodes. The array is copied before the awaited repository Upsert;
the response is returned after completion. A repository mutation of the original
list cannot change the receipt. The existing complete request snapshot prevents
caller changes during lookup from replacing the selected input.

The unchanged builder splits on commas, trims with .NET whitespace rules, removes
empty entries and keeps the first spelling and position of each distinct code
under StringComparer.OrdinalIgnoreCase. An enabled policy may have an empty
array. A disabled policy returns null, preserving the difference between absent
policy and an empty enabled selection; inactive raw controls are not acknowledged.
No request parsing, policy default, actor, authentication, CSRF, draft, membership,
mutation ordering or runtime retry behavior changes.

PageModel/repository tests exercise null/empty input, whitespace-only entries,
ordered ASCII duplicates, Unicode casing, nonbreaking/NEL/Unicode edge whitespace,
and a leading BOM which .NET does not trim. They preserve the distinction between
sharp-s and an expanded SS code. Separate tests cover removing an existing policy
and mutation of both the caller input during lookup and the built mutable list
during Upsert.

This is an intermediate server checkpoint. The modern callback now requires
seventeen other bounded contracts; it does not yet validate this additional
receipt or acknowledge code-list persistence. Finish that consumer contract
against its one serialized body before claiming an end-to-end applied-code
scope. JavaScript trim and full uppercase conversion are not interchangeable
with the server's trim and ordinal casing rules. A raw echoed selection cannot
substitute for the built ordered list. Keep all existing owner/context, pending,
checkpoint, newer-field, strict response and projection fences.

The runtime reference for the whitespace set is [.NET 10 String manipulation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/String.Manipulation.cs);
the ordinal casing implementation is [.NET 10 OrdinalCasing](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/Globalization/OrdinalCasing.Icu.cs).
These source references and bounded executed tests are not a complete browser
Unicode port or evidence of actual error matching, retry execution, database
durability/freshness, HTTP/provider/native/assistive behavior, QA/UAT, human
acceptance, transactionality or absence of partial effects.

Remaining work includes the code-list client gate, timeout, schema/provider,
membership/relations/activation/placement and clean-ack/session-baseline/idle-close
scopes. Renew independent exact complete-cohort review with immutable dependencies
before adoption. Rollback of this additive server receipt removes its snapshot
and response property together; the existing client does not depend on it yet.
Preserve drafts, definitions, audit, evidence and possible effects. Reverting
cannot undo writes. Published packages, hosts and delivery gates stay unchanged.
