<#
.SYNOPSIS
    Unofficial fixes for the Weikav D75 keyboard software ("D75 Keyboard" 1.0.0.0).

.DESCRIPTION
    1. Makes the physical Right Ctrl key remappable (the vendor UI never exposes it).
    2. Fixes and completes the hidden Italian translation and enables it.
    3. Optionally blocks the app's internet access (update checks) with a firewall rule.

    The script never ships vendor code: it edits the user's own installed copy.
    A backup of the original file is kept as resources\app.asar.bak.

.PARAMETER Restore
    Put back the original app.asar from the backup and remove the firewall rule.

.PARAMETER BlockUpdates
    Add the firewall rule without asking.

.PARAMETER NoBlockUpdates
    Skip the firewall rule without asking.

.PARAMETER NoItalian
    Do not switch the app language to Italian (the translation fixes are still applied).

.PARAMETER OutputPath
    Testing only: write the patched archive to this path instead of installing it.
#>
[CmdletBinding()]
param(
    [switch]$Restore,
    [switch]$BlockUpdates,
    [switch]$NoBlockUpdates,
    [switch]$NoItalian,
    [string]$OutputPath,
    [string]$UserAppData = $env:APPDATA
)

$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------
$InstallDir   = 'C:\Program Files (x86)\D75 Keyboard'
$AppExe       = Join-Path $InstallDir 'D75 Keyboard.exe'
$AsarPath     = Join-Path $InstallDir 'resources\app.asar'
$BackupPath   = Join-Path $InstallDir 'resources\app.asar.bak'
$OriginalHash = '9A2EB3F0A39657255FEAF3D705257A7EA574F428D2AAD58DE591EE12F819FF23'
$FirewallRule = 'D75 Keyboard - blocca aggiornamenti'
$ItalianIndex = 3   # langList = EN, CH, CN, IT, ES

# Right Ctrl fix: swap matrix entries 94 (AltRight, no physical key) and 96 (ControlRight)
# inside backend/others/SKLocation.js. Same length, so it is patched in place.
$SkOld = "_0x475809(0x18e),_0x475809(0x17a),'ControlRight'"
$SkNew = "'ControlRight',_0x475809(0x17a),_0x475809(0x18e)"

# Corrected Italian strings (key -> text). Original IT entries 6..30 are shifted by one.
$ItalianFix = [ordered]@{
    MACROSETTINGS      = 'Impostazione macro'
    DELAYMODE          = 'Modalità ritardo'
    DELAYRECORD        = 'Registra ritardo'
    FIVEMINDELAY       = 'Ritardo min. 5 ms'
    MSDELAY            = 'Ritardo ms'
    RELEASETOSTOP      = 'Rilascia per fermare'
    PRESSAGAINTOSTOP   = 'Premi di nuovo per fermare'
    TIMESTOSTOP        = 'Ripeti poi ferma'
    NO_                = 'N.'
    NAME               = 'Nome'
    MS100              = '100 ms'
    EFFECT             = 'Effetto'
    COLORSETTING       = 'Impostazione colore'
    LIGHTINGSPEED      = 'Velocità illuminazione'
    DEFAULT            = 'Ripristina tutto'
    SETTING            = 'Impostazioni'
    LANGUAGES          = 'Lingue'
    SAVE               = 'Salva'
    CANCEL             = 'Annulla'
    VERSION            = 'Versione'
    UPDATE             = 'Aggiorna'
    AUTOSTART          = "Avvia il software all'avvio di Windows"
    FactoryReset       = 'Ripristino impostazioni di fabbrica'
    HASNEWVERSION      = 'Nuovi aggiornamenti'
    CONFIGURATION      = 'Impostazioni'
    LIGHTINGSETTING    = 'Impostazione illuminazione'
    LEDSETTINGS        = 'Impostazione LED'
    ARROWKEYSWITCH     = 'Scambio tasti freccia'
    BROWSERCOLLECT     = 'Preferiti'
    SCROLLCLICK        = 'Clic rotellina'
    UNDISABLE          = 'Riabilita'
    HARDWARE           = 'Risoluzione problemi HW'
    GEEKCIRCLE         = 'Community'
    CENTERTHEEFFECT    = 'Centro effetto'
    GRADIENT           = 'Sfumatura'
    TIME               = 'Tempo'
    Starlight          = 'Luce stellare'
    Snow               = 'Neve'
    RIPPLE             = 'Increspatura'
    MERGE              = 'Unione'
    SW_Version         = 'Versione software'
    FW_Version         = 'Versione firmware'
    DebounceTime       = 'Tempo antirimbalzo'
    SelectLayout       = 'Seleziona layout'
    RippleBandUpDown   = "Banda d'onda su/giù"
    TwoBlock           = 'Due blocchi'
    RandomColor        = 'Colore casuale'
    DoubleWave         = 'Doppia onda'
    RetroSnake         = 'Serpente retrò'
    DoubleSpiral       = 'Doppia spirale'
    RippleBand         = "Banda d'onda"
    Kamehemeha         = 'Kamehameha'
    Wave90             = 'Onda 90°'
    Intersect          = 'Incrocio'
    Follow             = 'Inseguimento'
    SnakeUpDown        = 'Serpente su/giù'
    Customize          = 'Personalizza'
    Profile            = 'Profilo'
    TimedSleep         = 'Sospensione'
    TimedLightOff      = 'Spegnimento luci'
    minute             = 'min'
    Lighting01         = 'Onde in uscita'
    Lighting02         = 'Dissolvenza ombra'
    Lighting03         = 'Respiro'
    Lighting04         = 'Splendore radiante'
    Lighting05         = 'Pioggerella continua'
    Lighting06         = 'Rotazione'
    Lighting07         = 'Tramonto arcobaleno'
    Lighting08         = 'Respiro'
    Lighting09         = 'Luce fluttuante'
    Lighting10         = "Banda d'onda"
    Lighting11         = 'Piccola onda'
    Lighting12         = 'Ruota arcobaleno'
    Lighting13         = 'Ruota superba'
    Lighting14         = 'Scansione semplice'
    Lighting15         = 'Flusso continuo'
    Lighting16         = 'Sempre acceso'
    Lighting17         = 'Scintillio'
    Lighting18         = 'Onda di ritorno'
    GameMode           = 'Modalità gioco'
    OfficeMode         = 'Modalità ufficio'
}

# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------
function Write-Step($msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }
function Write-Ok($msg)   { Write-Host "    $msg" -ForegroundColor Green }
function Write-Warn2($msg){ Write-Host "    $msg" -ForegroundColor Yellow }

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-Sha256($path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }

function Stop-D75App {
    $procs = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $AppExe }
    if ($procs) {
        $procs | Stop-Process -Force
        Start-Sleep -Seconds 2
        Write-Ok 'D75 Keyboard closed.'
    }
}

$Utf8NoBom = New-Object Text.UTF8Encoding($false)
$Latin1    = [Text.Encoding]::GetEncoding(28591)

function Read-AsarHeader([string]$path) {
    $fs = [IO.File]::OpenRead($path)
    try {
        $br = New-Object IO.BinaryReader($fs)
        $magic = $br.ReadUInt32(); $hsize = $br.ReadUInt32(); $null = $br.ReadUInt32(); $slen = $br.ReadUInt32()
        if ($magic -ne 4) { throw 'Not a valid asar archive.' }
        $json = $Utf8NoBom.GetString($br.ReadBytes([int]$slen))
        [pscustomobject]@{ Json = $json; Base = [int64](8 + $hsize); Length = $fs.Length }
    } finally { $fs.Close() }
}

function Find-Entry([string]$json, [string]$fileName) {
    $rx = '"' + [regex]::Escape($fileName) + '":\{"size":(\d+),"offset":"(\d+)"\}'
    $m = [regex]::Matches($json, $rx)
    if ($m.Count -ne 1) { throw "Expected exactly one '$fileName' in the archive, found $($m.Count)." }
    [pscustomobject]@{ Match = $m[0]; Size = [int64]$m[0].Groups[1].Value; Offset = [int64]$m[0].Groups[2].Value }
}

function Read-Range([string]$path, [int64]$offset, [int64]$size) {
    $fs = [IO.File]::OpenRead($path)
    try {
        $buf = New-Object byte[] $size
        $null = $fs.Seek($offset, 'Begin')
        $read = 0
        while ($read -lt $size) { $n = $fs.Read($buf, $read, $size - $read); if ($n -le 0) { throw 'Unexpected end of file.' }; $read += $n }
        $buf
    } finally { $fs.Close() }
}

function ConvertTo-JsString([string]$s) {
    $s.Replace('\', '\\').Replace('"', '\"')
}

function Update-ItalianTable([string]$js) {
    $missing = @()
    foreach ($key in $ItalianFix.Keys) {
        $k = [regex]::Escape($key)
        $rx = '(?<pre>[{,]"?' + $k + '"?:\{[^{}]*?\bIT:")(?<val>(?:[^"\\]|\\.)*)"'
        $m = [regex]::Matches($js, $rx)
        if ($m.Count -ne 1) { $missing += $key; continue }
        $value = ConvertTo-JsString $ItalianFix[$key]
        $js = $js.Substring(0, $m[0].Groups['val'].Index) + $value + $js.Substring($m[0].Groups['val'].Index + $m[0].Groups['val'].Length)
    }
    if ($missing.Count) { throw "Translation keys not found: $($missing -join ', ')" }
    $js
}

# Build a patched archive from the pristine original.
function New-PatchedAsar([string]$source, [string]$target) {
    $h = Read-AsarHeader $source
    $dataLen = $h.Length - $h.Base

    # Right Ctrl fix (in place, same length)
    $sk = Find-Entry $h.Json 'SKLocation.js'
    $skText = $Latin1.GetString((Read-Range $source ($h.Base + $sk.Offset) $sk.Size))
    $first = $skText.IndexOf($SkOld, [StringComparison]::Ordinal)
    if ($first -lt 0 -or $skText.IndexOf($SkOld, $first + 1, [StringComparison]::Ordinal) -ge 0) {
        throw 'Right Ctrl patch location not found exactly once.'
    }

    # Italian table (rebuilt, appended at the end of the data region)
    $i18 = Find-Entry $h.Json 'i18n_Localization.js'
    $i18Text = $Utf8NoBom.GetString((Read-Range $source ($h.Base + $i18.Offset) $i18.Size))
    $newI18 = $Utf8NoBom.GetBytes((Update-ItalianTable $i18Text))

    # New header: only the i18n entry changes (new size, offset = end of old data)
    $newEntry = '"i18n_Localization.js":{"size":' + $newI18.Length + ',"offset":"' + $dataLen + '"}'
    $json = $h.Json.Substring(0, $i18.Match.Index) + $newEntry + $h.Json.Substring($i18.Match.Index + $i18.Match.Length)
    $jsonBytes = $Utf8NoBom.GetBytes($json)
    $pad = (4 - ($jsonBytes.Length % 4)) % 4
    $payload = 4 + $jsonBytes.Length + $pad
    $hsize = 4 + $payload
    $newBase = [int64](8 + $hsize)

    $in = [IO.File]::OpenRead($source)
    $out = [IO.File]::Create($target)
    try {
        $bw = New-Object IO.BinaryWriter($out)
        $bw.Write([uint32]4); $bw.Write([uint32]$hsize); $bw.Write([uint32]$payload); $bw.Write([uint32]$jsonBytes.Length)
        $bw.Write($jsonBytes)
        if ($pad) { $bw.Write((New-Object byte[] $pad)) }
        $bw.Flush()
        $null = $in.Seek($h.Base, 'Begin')
        $in.CopyTo($out, 16MB)
        $out.Write($newI18, 0, $newI18.Length)

        # apply the Right Ctrl swap in the copied data
        $newSk = $Latin1.GetBytes($SkNew)
        $null = $out.Seek($newBase + $sk.Offset + $first, 'Begin')
        $out.Write($newSk, 0, $newSk.Length)
    } finally { $in.Close(); $out.Close() }

    # verify
    $v = Read-AsarHeader $target
    $vi = Find-Entry $v.Json 'i18n_Localization.js'
    $back = Read-Range $target ($v.Base + $vi.Offset) $vi.Size
    if ([Convert]::ToBase64String($back) -ne [Convert]::ToBase64String($newI18)) { throw 'Verification failed (translations).' }
    $vs = Find-Entry $v.Json 'SKLocation.js'
    $vsText = $Latin1.GetString((Read-Range $target ($v.Base + $vs.Offset) $vs.Size))
    if ($vsText.IndexOf($SkNew, [StringComparison]::Ordinal) -lt 0) { throw 'Verification failed (Right Ctrl).' }
}

function Set-ItalianLanguage([string]$appData) {
    $db = Join-Path $appData 'D75_3M_Series\data\AppSettingDB.db'
    if (-not (Test-Path -LiteralPath $db)) {
        Write-Warn2 'App settings not found: open D75 Keyboard once, close it, then run this script again to switch to Italian.'
        return
    }
    $lines = [IO.File]::ReadAllLines($db, $Utf8NoBom)
    $obj = $lines[0] | ConvertFrom-Json
    $obj.onUsingLangindex = $ItalianIndex
    $obj.langList = @('EN', 'CH', 'CN', 'IT', 'ES')
    $lines[0] = $obj | ConvertTo-Json -Compress
    [IO.File]::WriteAllLines($db, $lines, $Utf8NoBom)
    Write-Ok 'Language set to Italian.'
}

# ---------------------------------------------------------------------------
# Test mode: build only
# ---------------------------------------------------------------------------
if ($OutputPath) {
    $src = if ((Test-Path -LiteralPath $BackupPath) -and (Get-Sha256 $BackupPath) -eq $OriginalHash) { $BackupPath } else { $AsarPath }
    if ((Get-Sha256 $src) -ne $OriginalHash) { throw 'Original app.asar not found (unknown version).' }
    New-PatchedAsar $src $OutputPath
    Write-Ok "Patched archive written to $OutputPath"
    return
}

# ---------------------------------------------------------------------------
# Elevation (keeps the caller's APPDATA for the language setting)
# ---------------------------------------------------------------------------
if (-not (Test-Admin)) {
    $args2 = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-UserAppData', "`"$UserAppData`"")
    if ($Restore)        { $args2 += '-Restore' }
    if ($BlockUpdates)   { $args2 += '-BlockUpdates' }
    if ($NoBlockUpdates) { $args2 += '-NoBlockUpdates' }
    if ($NoItalian)      { $args2 += '-NoItalian' }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $args2
    return
}

try {
    Write-Host 'Weikav D75 software patch' -ForegroundColor White

    if (-not (Test-Path -LiteralPath $AsarPath)) { throw "D75 Keyboard not found in $InstallDir" }

    # ---------------- Restore ----------------
    if ($Restore) {
        Write-Step 'Restoring the original software'
        if (-not (Test-Path -LiteralPath $BackupPath)) { throw 'No backup (app.asar.bak) found.' }
        Stop-D75App
        Copy-Item -LiteralPath $BackupPath -Destination $AsarPath -Force
        Write-Ok 'Original app.asar restored.'
        if (Get-NetFirewallRule -DisplayName $FirewallRule -ErrorAction SilentlyContinue) {
            Remove-NetFirewallRule -DisplayName $FirewallRule
            Write-Ok 'Firewall rule removed.'
        }
        Write-Host "`nDone. Your key assignments stay stored in the keyboard." -ForegroundColor Green
        return
    }

    # ---------------- Patch ----------------
    Write-Step 'Checking the installed version'
    Stop-D75App
    $currentHash = Get-Sha256 $AsarPath
    if ($currentHash -eq $OriginalHash) {
        $source = $AsarPath
        Write-Ok 'Original D75 Keyboard 1.0.0.0 found.'
    } elseif ((Test-Path -LiteralPath $BackupPath) -and (Get-Sha256 $BackupPath) -eq $OriginalHash) {
        $source = $BackupPath
        Write-Ok 'Already patched before: rebuilding from the original backup.'
    } else {
        throw "Unknown app.asar version (SHA-256 $currentHash). Nothing was changed."
    }

    if ($source -eq $AsarPath -and -not (Test-Path -LiteralPath $BackupPath)) {
        Write-Step 'Creating backup'
        Copy-Item -LiteralPath $AsarPath -Destination $BackupPath
        Write-Ok "Backup: $BackupPath"
    }

    Write-Step 'Applying fixes (Right Ctrl + Italian translation)'
    $tmp = Join-Path $env:TEMP ('app.asar.' + [guid]::NewGuid().ToString('N'))
    try {
        New-PatchedAsar $source $tmp
        Copy-Item -LiteralPath $tmp -Destination $AsarPath -Force
    } finally { if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force } }
    Write-Ok 'Software patched.'

    if (-not $NoItalian) {
        Write-Step 'Switching the app to Italian'
        Set-ItalianLanguage $UserAppData
    }

    $block = $BlockUpdates
    if (-not $BlockUpdates -and -not $NoBlockUpdates) {
        $answer = Read-Host "`nBlock the app's internet access (update checks)? An update would undo this patch. [Y/n]"
        $block = ($answer -eq '' -or $answer -match '^[yYsS]')
    }
    if ($block) {
        Write-Step 'Blocking updates'
        if (-not (Get-NetFirewallRule -DisplayName $FirewallRule -ErrorAction SilentlyContinue)) {
            New-NetFirewallRule -DisplayName $FirewallRule -Direction Outbound -Program $AppExe -Action Block -Profile Any | Out-Null
        }
        Write-Ok "Firewall rule '$FirewallRule' active."
    }

    Write-Host "`nDone! Open D75 Keyboard, set your keys and press Save." -ForegroundColor Green
    Write-Host 'The "Alt" square next to the space bar now controls the physical Right Ctrl key.'
} catch {
    Write-Host "`nERROR: $($_.Exception.Message)" -ForegroundColor Red
} finally {
    if (-not $OutputPath) { Write-Host ''; Read-Host 'Press Enter to close' | Out-Null }
}
