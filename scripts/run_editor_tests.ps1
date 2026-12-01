<#
.SYNOPSIS
Runs the Editor EditMode tests on a throwaway copy of TestHost~ placed outside the package folder.

.DESCRIPTION
Unity 6000.x gives 12/17 when TestHost~ lives inside the package folder (decision D-01EGF616).
This script copies the test host (Assets, Packages, ProjectSettings, .vsconfig; no Library)
to a temporary folder outside the repo, points the package dependency at the absolute path
of this repo, and runs Unity in batchmode with -runTests -testPlatform EditMode.
It fails when any test fails or when no tests run. TestHost~ in the repo is not modified.

.PARAMETER UnityExe
Full path to Unity.exe, e.g. "C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe".

.PARAMETER ResultsDir
Where the NUnit XML and the Unity log are written. Must be outside the repo: results inside the package folder make Unity 2021 fail the Prefab Mode tests. Default: the system temp folder, uuia-editor-test-results.

.PARAMETER KeepCopy
Keep the temporary copy of the host for inspection.

.EXAMPLE
.\scripts\run_editor_tests.ps1 -UnityExe "C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Unity.exe"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$UnityExe,

    [string]$ResultsDir,

    [switch]$KeepCopy
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$hostSource = Join-Path $repoRoot 'TestHost~'
if (-not (Test-Path $hostSource)) { throw "No existe el host de tests: $hostSource" }
if (-not (Test-Path $UnityExe)) { throw "No existe Unity: $UnityExe" }

if (-not $ResultsDir) { $ResultsDir = Join-Path ([System.IO.Path]::GetTempPath()) 'uuia-editor-test-results' }
New-Item -ItemType Directory -Path $ResultsDir -Force | Out-Null
$ResultsDir = (Resolve-Path $ResultsDir).Path
$repoPrefix = $repoRoot.TrimEnd('\') + '\'
if ($ResultsDir.Equals($repoRoot, [System.StringComparison]::OrdinalIgnoreCase) -or $ResultsDir.StartsWith($repoPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "ResultsDir no puede estar dentro del repo ($ResultsDir): Unity 2021 falla los PrefabMode con resultados dentro del paquete."
}
$xmlPath = Join-Path $ResultsDir 'editmode.xml'
$logPath = Join-Path $ResultsDir 'editmode.log'
Remove-Item -Path $xmlPath, $logPath -ErrorAction SilentlyContinue

$tmpRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('uuia-editor-tests-' + [guid]::NewGuid().ToString('N'))
$project = Join-Path $tmpRoot 'TestHost~'

try {
    # 1. Copy the host without Library, Logs or generated files.
    New-Item -ItemType Directory -Path $project -Force | Out-Null
    foreach ($item in 'Assets', 'Packages', 'ProjectSettings', '.vsconfig') {
        $source = Join-Path $hostSource $item
        if (Test-Path $source) { Copy-Item -Path $source -Destination $project -Recurse -Force }
    }

    # 2. Point the package dependency at the absolute path of this repo (forward slashes).
    $manifestPath = Join-Path $project 'Packages\manifest.json'
    $manifest = Get-Content -Path $manifestPath -Raw | ConvertFrom-Json
    if (-not $manifest.dependencies.'com.marcaguera.unity-ui-agent') {
        throw "El manifest de la copia no declara com.marcaguera.unity-ui-agent"
    }
    $manifest.dependencies.'com.marcaguera.unity-ui-agent' = 'file:' + ($repoRoot -replace '\\', '/')
    $json = $manifest | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText($manifestPath, $json, (New-Object System.Text.UTF8Encoding($false)))

    # 3. Run the EditMode tests in batchmode. No -nographics.
    Write-Host "Copia de tests: $project"
    Write-Host "Ejecutando EditMode con $UnityExe ..."
    $unityArgs = @(
        '-batchmode', '-projectPath', $project,
        '-runTests', '-testPlatform', 'EditMode',
        '-testResults', $xmlPath, '-logFile', $logPath
    )
    & $UnityExe @unityArgs | Out-Null
    $unityExit = $LASTEXITCODE

    # 4. Read the XML: Unity exits non-zero on failures, but the XML is the source of truth.
    if (-not (Test-Path $xmlPath)) {
        throw "Unity no dejó XML de resultados (exit $unityExit). Revisa el log: $logPath"
    }
    [xml]$report = Get-Content -Path $xmlPath -Raw
    $run = $report.'test-run'
    $total = [int]$run.total
    $passed = [int]$run.passed
    $failed = [int]$run.failed
    $skipped = [int]$run.skipped
    Write-Host "EditMode: $passed pasan, $failed fallan, $skipped ignorados, $total en total (Unity exit $unityExit)"
    Write-Host "XML: $xmlPath"
    Write-Host "Log: $logPath"

    if ($total -eq 0) { throw "No se ejecutó ningún test. Revisa el log: $logPath" }
    if ($failed -gt 0) { throw "$failed test(s) fallan. Revisa $xmlPath" }
    exit 0
}
finally {
    if (-not $KeepCopy) {
        Remove-Item -Path $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
