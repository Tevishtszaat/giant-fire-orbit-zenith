# Double-click Install.cmd. Finds Empyrion, downloads BepInEx, compiles
# Hullwalker against that install, and turns the client EAC flag off.
param([switch]$NoPause)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 } catch {}

$Here = $PSScriptRoot
$Url = (Get-Content -Raw (Join-Path $Here 'installer\bepinex.url')).Trim()

function Say($text) { Write-Host $text }

function Resolve-EmpyrionClient($Folder) {
    if (-not $Folder) { return $null }
    $direct = Join-Path $Folder 'Empyrion.exe'
    $directManaged = Join-Path $Folder 'Empyrion_Data\Managed'
    if ((Test-Path $direct) -and (Test-Path $directManaged)) {
        return (Resolve-Path $Folder).Path
    }
    $nested = Join-Path $Folder 'Client\Empyrion.exe'
    $nestedManaged = Join-Path $Folder 'Client\Empyrion_Data\Managed'
    if ((Test-Path $nested) -and (Test-Path $nestedManaged)) {
        return (Resolve-Path (Join-Path $Folder 'Client')).Path
    }
    return $null
}
function Find-Empyrion {
    if ($env:EMPYRION_DIR) {
        $hit = Resolve-EmpyrionClient $env:EMPYRION_DIR
        if ($hit) { return $hit }
    }
    $roots = New-Object System.Collections.Generic.List[string]
    foreach ($reg in @(
        'HKCU:\Software\Valve\Steam',
        'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam',
        'HKLM:\SOFTWARE\Valve\Steam'
    )) {
        try {
            $prop = Get-ItemProperty $reg -ErrorAction Stop
            foreach ($name in @('SteamPath', 'InstallPath')) {
                $value = $prop.$name
                if ($value) { $roots.Add($value) }
            }
        } catch {}
    }
    $libs = New-Object System.Collections.Generic.List[string]
    foreach ($root in $roots) {
        $libs.Add($root)
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (-not (Test-Path $vdf)) { continue }
        $text = Get-Content -Raw $vdf
        foreach ($match in [regex]::Matches($text, '"path"\s+"([^"]+)"')) {
            $libs.Add(($match.Groups[1].Value -replace '\\\\', '\'))
        }
    }
    foreach ($lib in $libs) {
        $game = Join-Path $lib 'steamapps\common\Empyrion - Galactic Survival'
        $hit = Resolve-EmpyrionClient $game
        if ($hit) { return $hit }
    }
    Say 'Empyrion.exe was not found in a Steam library.'
    $typed = Read-Host 'Paste the folder that contains Empyrion.exe (or the install root)'
    $hit = Resolve-EmpyrionClient $typed
    if (-not $hit) { throw "Empyrion.exe is not in $typed" }
    return $hit
}

function Install-BepInEx($Game) {
    $door = Join-Path $Game 'libdoorstop.so'
    if (Test-Path $door) { Remove-Item -Force $door }
    $winhttp = Join-Path $Game 'winhttp.dll'
    $core = Join-Path $Game 'BepInEx\core\BepInEx.dll'
    if ((Test-Path $winhttp) -and (Test-Path $core)) {
        Say 'BepInEx     already installed'
        return
    }
    Say 'Downloading BepInEx 5.4.23.2 (Windows x64)...'
    $zip = Join-Path $env:TEMP 'BepInEx_win_x64_5.4.23.2.zip'
    Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing
    Expand-Archive -Path $zip -DestinationPath $Game -Force
    if (-not (Test-Path $winhttp)) { throw 'BepInEx zip did not contain winhttp.dll.' }
    Say 'BepInEx     installed'
}

function Build-Plugin($Game) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path $csc)) {
        $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path $csc)) {
        throw 'The .NET Framework compiler (csc.exe) is missing. Enable ".NET Framework 4.8" in Windows Features and run this again.'
    }
    # Keep the Framework csc.rsp (it defines System.Object). Unity 2022 also needs its
    # own netstandard.dll and UnityEngine.dll or MonoBehaviour and Attribute fail.
    $refs = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    $managed = Join-Path $Game 'Empyrion_Data\Managed'
    foreach ($name in @(
        'netstandard.dll',
        'UnityEngine.dll',
        'UnityEngine.CoreModule.dll',
        'UnityEngine.PhysicsModule.dll',
        'UnityEngine.IMGUIModule.dll',
        'UnityEngine.InputLegacyModule.dll'
    )) {
        $path = Join-Path $managed $name
        if (-not (Test-Path $path)) { throw "Missing $path" }
        $full = (Resolve-Path $path).Path
        $seen[$full.ToLowerInvariant()] = $true
        $refs.Add($full)
    }
    # UnityEngine.dll forwards types into modules. Reference every module so the
    # next one (TerrainPhysics, Terrain, ...) does not fail the compile.
    Get-ChildItem -Path $managed -Filter 'UnityEngine*.dll' | ForEach-Object {
        $key = $_.FullName.ToLowerInvariant()
        if ($seen.ContainsKey($key)) { return }
        $seen[$key] = $true
        $refs.Add($_.FullName)
    }
    foreach ($rel in @('BepInEx\core\BepInEx.dll', 'BepInEx\core\0Harmony.dll')) {
        $path = Join-Path $Game $rel
        if (-not (Test-Path $path)) { throw "Missing $path" }
        $refs.Add((Resolve-Path $path).Path)
    }
    $cscArgs = New-Object System.Collections.Generic.List[string]
    $cscArgs.Add('/nologo')
    $cscArgs.Add('/target:library')
    $cscArgs.Add('/optimize+')
    $outDir = Join-Path $Here 'client\bin'
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $out = Join-Path $outDir 'Hullwalker.Client.dll'
    $cscArgs.Add("/out:$out")
    foreach ($file in $refs) { $cscArgs.Add("/reference:$file") }
    $cscArgs.Add((Join-Path $Here 'client\HullwalkerPlugin.cs'))
    & $csc $cscArgs.ToArray()
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $out)) {
        throw 'The plugin did not compile.'
    }
    $plugins = Join-Path $Game 'BepInEx\plugins'
    New-Item -ItemType Directory -Force -Path $plugins | Out-Null
    Copy-Item -Force $out (Join-Path $plugins 'Hullwalker.Client.dll')
    Say "Plugin      $(Join-Path $plugins 'Hullwalker.Client.dll')"
}

function Disable-Eac {
    $reg = 'HKCU:\Software\Eleon Game Studios\Empyrion - Galactic Survival'
    New-Item -Path $reg -Force | Out-Null
    New-ItemProperty -Path $reg -Name 'UseEAC_h2934528033' -PropertyType DWord -Value 0 -Force | Out-Null
    Say 'EAC         off for this Windows user. Official servers that require EAC will refuse you until you turn it back on (Options, Misc, Start with EAC).'
}

function Hide-Manager($Game) {
    $cfg = Join-Path $Game 'BepInEx\config\BepInEx.cfg'
    if (-not (Test-Path $cfg)) { return }
    $text = [IO.File]::ReadAllText($cfg)
    if ($text -match 'HideManagerGameObject\s*=\s*false') {
        $text = $text -replace 'HideManagerGameObject\s*=\s*false', 'HideManagerGameObject = true'
        [IO.File]::WriteAllText($cfg, $text)
        Say 'BepInEx     manager hidden so Empyrion cannot delete it'
    }
}

function Version-Newer([string]$Remote, [string]$Local) {
    $r = $Remote.Trim().Split('.')
    $l = $Local.Trim().Split('.')
    $n = [Math]::Max($r.Length, $l.Length)
    for ($i = 0; $i -lt $n; $i++) {
        $rv = 0
        $lv = 0
        if ($i -lt $r.Length) { [void][int]::TryParse($r[$i], [ref]$rv) }
        if ($i -lt $l.Length) { [void][int]::TryParse($l[$i], [ref]$lv) }
        if ($rv -gt $lv) { return $true }
        if ($rv -lt $lv) { return $false }
    }
    return $false
}

function Update-Self {
    $verFile = Join-Path $Here 'VERSION'
    $local = '0'
    if (Test-Path $verFile) { $local = (Get-Content -Raw $verFile).Trim() }
    $urlFile = Join-Path $Here 'installer\update.url'
    if (-not (Test-Path $urlFile)) {
        Say "Update      keeping $local (this copy has no update address)"
        return
    }
    $base = (Get-Content -Raw $urlFile).Trim().TrimEnd('/')
    if ($base -notmatch '^https?://') {
        Say "Update      keeping $local (this copy has no update address)"
        return
    }
    try {
        $meta = Invoke-RestMethod -Uri "$base/hullwalker/version.json" -UseBasicParsing
        $remote = [string]$meta.version
        if (-not (Version-Newer $remote $local)) {
            Say "Update      already $local"
            return
        }
        Say "Update      $local -> $remote"
        $dest = Join-Path $Here 'client\HullwalkerPlugin.cs'
        Invoke-WebRequest -Uri "$base/hullwalker/HullwalkerPlugin.cs" -OutFile $dest -UseBasicParsing
        [IO.File]::WriteAllText($verFile, $remote.Trim() + "`n")
        Say 'Update      plugin imported'
    } catch {
        Say "Update      site unreachable, keeping $local"
    }
}

try {
    if (Get-Process -Name 'Empyrion' -ErrorAction SilentlyContinue) {
        throw 'Empyrion is running. Quit it, then run this installer again.'
    }
    $game = Find-Empyrion
    Say "Game        $game"
    Update-Self
    Install-BepInEx $game
    Hide-Manager $game
    Build-Plugin $game
    Disable-Eac
    Say ''
    Say 'Done. Launch Empyrion from Steam, stand on a ship, F9 toggles the lock. F8 is the game FPS counter.'
    Say 'This is a client plugin. A dedicated server does not get a copy.'
    Say 'Windows loads winhttp.dll by itself. No Steam launch option is required.'
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    if (-not $NoPause) { Read-Host 'Press Enter to close' }
    exit 1
}
if (-not $NoPause) { Read-Host 'Press Enter to close' }
