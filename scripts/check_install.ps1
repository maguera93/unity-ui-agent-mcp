# Comprueba el paso 1 del README en un proyecto Unity limpio:
#   1. crea un proyecto vacio en batchmode,
#   2. anade el paquete por la URL git que figura en README.md,
#   3. compila el proyecto y falla si hay errores de compilacion.
# Uso:
#   powershell -ExecutionPolicy Bypass -File scripts\check_install.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\check_install.ps1 -UnityExe "C:\...\Unity.exe" -WorkDir "C:\tmp\ui-agent-check"

param(
    [string]$UnityExe = "C:\Program Files\Unity\Hub\Editor\2021.3.28f1\Editor\Unity.exe",
    [string]$WorkDir = (Join-Path $env:TEMP "unity-ui-agent-check"),
    [string]$PackageName = "com.marcaguera.unity-ui-agent"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$readme = Join-Path $repoRoot "README.md"

if (-not (Test-Path $UnityExe)) { throw "No se encuentra Unity en '$UnityExe'. Pasa -UnityExe." }

# 1. URL de instalacion tal como la escribe el README (bloque de codigo tras 'Add package from git URL').
$readmeText = Get-Content -Raw -Encoding UTF8 $readme
$pattern = '(?s)Add package from git URL.*?```\s*(https://github\.com/[^\s`]+?\.git)\s*```'
$match = [regex]::Match($readmeText, $pattern)
if (-not $match.Success) { throw "README.md: no encuentro la URL git de instalacion del paso 1." }
$gitUrl = $match.Groups[1].Value
Write-Host "URL del README: $gitUrl"

# 2. Proyecto limpio.
if (Test-Path $WorkDir) { Remove-Item -Recurse -Force $WorkDir }
New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
$project = Join-Path $WorkDir "CleanProject"
$logCreate = Join-Path $WorkDir "create.log"
$logBuild = Join-Path $WorkDir "build.log"

function Invoke-Unity([string[]]$UnityArgs) {
    # Unity.exe es una app GUI: se lanza con Start-Process -Wait para obtener su exit code real.
    $p = Start-Process -FilePath $UnityExe -ArgumentList $UnityArgs -Wait -PassThru -NoNewWindow
    return $p.ExitCode
}

$exit = Invoke-Unity @("-batchmode", "-nographics", "-createProject", "`"$project`"", "-quit", "-logFile", "`"$logCreate`"")
if ($exit -ne 0) { throw "Unity no creo el proyecto (exit $exit). Ver $logCreate" }

# 3. Anadir el paquete por URL git (como hace el README).
$manifestPath = Join-Path $project "Packages\manifest.json"
$manifest = Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json
$manifest.dependencies | Add-Member -NotePropertyName $PackageName -NotePropertyValue $gitUrl -Force
$manifest | ConvertTo-Json -Depth 10 | Set-Content -Encoding UTF8 $manifestPath

# 4. Compilar: Unity importa el paquete y compila los scripts.
$exit = Invoke-Unity @("-batchmode", "-nographics", "-projectPath", "`"$project`"", "-quit", "-logFile", "`"$logBuild`"")

$logText = Get-Content -Raw $logBuild
$errors = [regex]::Matches($logText, '(?m)^.*error CS\d+.*$')
$packageDir = Join-Path $project "Library\PackageCache"
$installed = @(Get-ChildItem -Path $packageDir -Directory -Filter "$PackageName*" -ErrorAction SilentlyContinue)

Write-Host "Unity exit code: $exit"
Write-Host "Paquete instalado en PackageCache: $($installed.Count -gt 0)"
Write-Host "Errores de compilacion (CS): $($errors.Count)"
if ($errors.Count -gt 0) { $errors | Select-Object -First 20 | ForEach-Object { Write-Host $_.Value } }

if ($exit -ne 0 -or $errors.Count -gt 0 -or $installed.Count -eq 0) {
    throw "Instalacion limpia fallida. Logs en $WorkDir"
}
Write-Host "OK: el paso 1 del README funciona en un proyecto limpio. Logs en $WorkDir"
