$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
if (-not $env:EMPYRION_DIR) { throw "Set EMPYRION_DIR to the folder that contains Empyrion.exe" }
if (-not $env:BEPINEX_DIR) { $env:BEPINEX_DIR = Join-Path $env:EMPYRION_DIR "BepInEx\core" }
dotnet build -c Release
Write-Host "Built bin\Hullwalker.Client.dll — copy it to BepInEx\plugins\"
