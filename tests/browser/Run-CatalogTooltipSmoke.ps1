<#
.SYNOPSIS
Verifies actual catalog and AG Grid tooltip consumers against explicit Foundation source in an isolated headless Chromium browser.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ZoorceRoot,
    [Parameter(Mandatory = $true)][string]$GridAssetPath,
    [Parameter(Mandatory = $true)][string]$ResultsDirectory,
    [string]$BrowserPath = (Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe')
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$zoorce = (Resolve-Path -LiteralPath $ZoorceRoot).Path
$gridAsset = (Resolve-Path -LiteralPath $GridAssetPath).Path
$gridHash = (Get-FileHash -LiteralPath $gridAsset -Algorithm SHA256).Hash
if ($gridHash -ne '5FC8736CC0726DCD2E2901681180462FE4D1A519B31A2B4AB7268A97A52A3532') {
    throw 'The fixture requires the recorded AG Grid Community 36.3.0 bundle.'
}
$fixture = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'catalog-tooltip-smoke.html')).Path
$results = [System.IO.Path]::GetFullPath($ResultsDirectory)
New-Item -ItemType Directory -Path $results -Force | Out-Null
$run = 'catalog-tooltip-browser-' + [Guid]::NewGuid().ToString('N')
$profile = Join-Path $results ($run + '-profile')
$domPath = Join-Path $results ($run + '-dom.html')
$errorPath = Join-Path $results ($run + '-stderr.log')
$rootUri = [System.Uri]::new($repo + [System.IO.Path]::DirectorySeparatorChar).AbsoluteUri
$zoorceUri = [System.Uri]::new($zoorce + [System.IO.Path]::DirectorySeparatorChar).AbsoluteUri
$url = [System.Uri]::new($fixture).AbsoluteUri + '?krackendRoot=' + [System.Uri]::EscapeDataString($rootUri) +
    '&zoorceRoot=' + [System.Uri]::EscapeDataString($zoorceUri) + '&gridAsset=' + [System.Uri]::EscapeDataString([System.Uri]::new($gridAsset).AbsoluteUri)
$arguments = @('--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-background-networking',
    '--disable-component-update', '--window-size=1000,800', '--virtual-time-budget=25000', '--dump-dom',
    ('--user-data-dir="' + $profile + '"'), $url)
$process = Start-Process -FilePath $BrowserPath -ArgumentList $arguments -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $domPath -RedirectStandardError $errorPath
if (-not $process.WaitForExit(45000)) { throw 'The isolated browser did not finish; reconcile its retained run before retrying.' }
if ($process.ExitCode -ne 0) { throw 'The browser failed; inspect its retained stderr.' }
$dom = Get-Content -LiteralPath $domPath -Raw
$match = [regex]::Match($dom, '<pre id="result">([\s\S]*?)</pre>')
if (-not $match.Success) { throw 'Browser fixture did not produce a result.' }
$result = [System.Net.WebUtility]::HtmlDecode($match.Groups[1].Value) | ConvertFrom-Json
if (-not $result.completed -or $null -eq $result.passed -or $null -eq $result.failed) { throw 'Browser fixture result is incomplete; inspect retained DOM progress.' }
$sources = @(
    (Join-Path $repo 'src\Krackend.Sagas.Orchestrations.WebUI.Shell\wwwroot\js\orchestrator-ag-grid.js'),
    (Join-Path $repo 'src\Krackend.Sagas.Orchestrations.WebUI.Shell\wwwroot\js\orchestrator-catalog-ui.js'),
    (Join-Path $repo 'src\Krackend.Sagas.Orchestrations.ControlPlane.WebUI\wwwroot\js\orchestrator-catalog.js'),
    (Join-Path $repo 'src\Krackend.Sagas.Orchestrations.WebUI.Shell\wwwroot\css\orchestrator-catalog.css'),
    (Join-Path $repo 'src\Krackend.Sagas.Orchestrations.WebUI.Shell\wwwroot\vendor\bootstrap\bootstrap.min.css'),
    (Join-Path $zoorce 'src\Zoorce.Web.UI.Foundation\wwwroot\js\zoorce-foundation-tooltips.js'),
    (Join-Path $zoorce 'src\Zoorce.Web.UI.Foundation\wwwroot\css\zoorce-foundation-tooltip.css'),
    (Join-Path $zoorce 'src\Zoorce.Web.UI\wwwroot\css\zoorce.css'), $gridAsset, $fixture
)
$evidence = [ordered]@{
    browserVersion = (Get-Item -LiteralPath $BrowserPath).VersionInfo.FileVersion
    gridAssetUrl = 'https://cdn.jsdelivr.net/npm/ag-grid-community@36.3.0/dist/ag-grid-community.min.js'
    passed = @($result.passed); failed = @($result.failed)
    sourceHashes = @($sources | ForEach-Object { [ordered]@{ path=$_; sha256=(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash } })
    domPath=$domPath; stderrPath=$errorPath; profilePath=$profile
}
$evidencePath = Join-Path $results ($run + '-result.json')
$evidence | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $evidencePath -Encoding utf8
[pscustomobject]@{ Passed=@($result.passed).Count; Failed=@($result.failed).Count; EvidencePath=$evidencePath }
if (@($result.failed).Count -ne 0) { throw 'Catalog browser checks failed; inspect the retained result.' }
