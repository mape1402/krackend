# EC-116 matched dialog dependency

The shell consumes the exact private `Zoorce.Web.UI` version
`0.0.0-build.52674816626.1`. Its committed NuGet lock retains the complete
12-package aggregate graph. The publisher also produced the optional SignalR
package; that thirteenth package is not a shell dependency.

The approved publisher is [elysium-delivery run 52674816626](https://github.com/mape1402/elysium-delivery/actions/runs/52674816626).
It checked out Zoorce `84aac3930fd3eac7de064b50b601459d38e4b6f1`, which includes
the integrated shared-dialog and grid fixes, built and verified it, published
all thirteen packages privately and restored/built a fresh registry consumer.
Artifact `18208867519` retains the actual archives and their manifest. The
unmodified manifest is [ec116-zoorce.json](ec116-zoorce.json); it distinguishes
the library source commit from the publisher repository and commit.

`NuGet.Config` maps `Zoorce.*` to the existing private registry. Supply that
source's credentials through the standard
`NuGetPackageSourceCredentials_elysium` environment variable using an authorized
reader account. No credential is stored in the repository. The verification job
has `packages:read`; the package must also grant that consumer repository access.
CI uses locked restore for the shell and runs the archive/cohort assertions
before the complete WebUI JavaScript suite.

After restoring the solution, run:

```sh
node --test tests/Krackend.Sagas.Orchestrations.Tests/WebUI/JavaScript/*.test.cjs tests/Krackend.Sagas.Orchestrations.Tests/WebUI/*.test.cjs
dotnet test tests/Krackend.Sagas.Orchestrations.Tests/Krackend.Sagas.Orchestrations.Tests.csproj -c Release -f net10.0 --no-restore --filter FullyQualifiedName~WebUI
```

The package assertions compare every consumed Zoorce archive with its publisher
SHA-256 and reject a mixed cohort. To exercise the real published Foundation
assets in Chromium, make Playwright and its browser available to Node and run:

```sh
node tests/browser/Run-NodeWizardPackageSmoke.cjs
```

Add `--legacy-control` when the original public Foundation 1.4.0 package is also
in the NuGet cache. Both original dependency controls must reject opening the
editor, reproducing the reported integration failure. Both matched controls must
open, retain dirty edits on a declined discard, close on explicit discard and
submit activation once only after explicit consent. The smoke uses the actual
published form-state/dialog scripts, production persistence/request adapters and
both production opening/completion handlers. Fields, configuration readiness and
transport are controlled test ports; this does not declare installed-host QA,
deployment or UAT complete.
