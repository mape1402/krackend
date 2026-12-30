# EC-131 private SDK candidate

The Metadata inline-diagnostics correction consumes the immutable ButterMorph
build `0.0.0-build.52649223807.1` from the existing private controller. Its source
is `b93ee5a2e34b8cf9ff04ef2334397ed72341e8ac`, the rebase integration of reviewed
ButterMorph PR #31. Publisher run:
<https://github.com/mape1402/elysium-delivery/actions/runs/52649223807>.

The nine-package publisher manifest digest is
`69c03accf6503faf0430d04e5ce180882292da31fdb89d3bf2ed92959d25f10d`.
The retained qualified artifact's SHA-256 is
`2d794080a476a542647d8d1c9b7f6005a7bf1b3df80769fb114faab6367d068c`.
These identities select actual published candidate bytes; earlier
`2.1.6-ec131.local.1` packages remain historical test fixtures.

`ButterMorphVersion` selects the complete dependency family. The repository
NuGet configuration maps that family to the private feed and contains no
credentials. CI restores with its existing read-only GitHub job token; the
consuming repository must have package read access. Local developers use the
approved package-reader configuration, never a publishing credential committed
to this repository. The isolated local qualification uses the downloaded,
hash-verified publisher artifact as its package source.

The public release is separate from this private adoption. After the full
delivery's human acceptance, its release metadata must supply the approved
stable `ButterMorphVersion` and matching final dependency bundle. The EC-337
controller allows that specific dependency property and applies it to source
checks and final packaging. No public version or acceptance is inferred here.

Rollback restores the previous dependency selection and configuration alongside
the previous application candidate. Preserve the private package versions,
publisher receipts and consumer evidence. The previous public SDK 2.1.5 lacks
the typed Metadata diagnostics and must not be reported as an EC-131 fix.
