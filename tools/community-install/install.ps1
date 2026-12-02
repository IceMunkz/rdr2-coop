# RDR2 Co-op Community Fixes: one-click installer (Install.bat runs this).
# Plain PowerShell so anyone can read what it does before running it:
#  1. finds Red Dead Redemption 2 (Steam, Rockstar Games Launcher or Epic), or asks where it is;
#  2. backs up your story saves (Documents\Rockstar Games\Red Dead Redemption 2\Profiles);
#  3. installs ScriptHookRDR2 if it's missing. Its author doesn't allow it to be bundled, so this opens its official
#     page (dev-c.com) for you to download it, then picks the zip up from your Downloads folder and checks its SHA-256;
#  4. copies the co-op mod (RDR2Coop.asi and the RDR2Coop folder) into the game folder;
#  5. if none of your saves is past Chapter 1 (you can't join a friend from the snowy mountains), offers a starter
#     save at the start of Chapter 2, copied into an EMPTY save slot (your own saves are never overwritten);
#  6. asks your name and whether you host or join, and writes scripts\RDR2Coop.ini (kept if you already have one);
#  7. if you host, offers a Windows Firewall rule for RDR2.exe on UDP 27460 (asks Windows for admin rights).
# Nothing is downloaded except what you download yourself in step 3. Uninstall.bat takes it all out again.
param(
    [string]$GameDir,                 # skip the search (also for testing)
    [string]$Name, [ValidateSet('', 'host', 'join')][string]$Mode = '',
    [string]$Server, [string]$Password, [string]$Network = '',   # Network: 'private' (Tailscale/LAN) or 'internet'
    [ValidateSet('', 'yes', 'no')][string]$StarterSave = '',
    [string]$ProfilesDir,             # the game's Profiles folder (default: Documents\Rockstar Games\Red Dead Redemption 2\Profiles)
    [switch]$SkipSaveBackup, [switch]$NoFirewall, [switch]$NoPause
)
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Files = Join-Path $Here 'files'
$ShrZip = 'ScriptHookRDR2_1.0.1491.17.zip'
$ShrSha256 = 'A3BE69DCD33E6CFFE316D7C17EE5C4F7FCEDF0C7B7FA8CF68177398E6594C39F'
$ShrPage = 'https://www.dev-c.com/rdr2/scripthookrdr2/'
$GameVersion = '1.0.1491.50'
$Port = 27460
$FirewallRule = 'RDR2 Co-op server'
# Chapter 1's story missions, as a save's title names them: a save titled with one of these is still in the mountains.
$Chapter1 = '^(\(Autosave\) )?(Outlaws from the West|Enter, Pursued by a Memory|Old Friends|Who the Hell is Leviticus Cornwall\?)'
if (-not $ProfilesDir) { $ProfilesDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Rockstar Games\Red Dead Redemption 2\Profiles' }

# A save's title as the game's Load menu shows it ("Eastward Bound (7.2%) - 12/01/22 14:56:52"): UTF-16 text after a
# 4-byte header. Empty if it doesn't look like one.
function Get-SaveTitle([string]$path) {
    try {
        $fs = [IO.File]::OpenRead($path); $b = New-Object byte[] 512; $n = $fs.Read($b, 0, 512); $fs.Close()
        $m = [regex]::Match([Text.Encoding]::Unicode.GetString($b, 4, $n - 4), '^[\x20-\x7E]{3,}')
        return $m.Value
    } catch { return '' }
}

function Say([string]$t, [string]$c = 'Gray') { Write-Host $t -ForegroundColor $c }
function Step([string]$t) { Write-Host ''; Write-Host "== $t" -ForegroundColor Cyan }
function Ask([string]$q, [string]$default = '') {
    $p = if ($default) { "$q [$default]" } else { $q }
    $a = Read-Host $p
    if ([string]::IsNullOrWhiteSpace($a)) { return $default } else { return $a.Trim() }
}
function YesNo([string]$q, [bool]$default = $true) {
    $a = Ask ($q + $(if ($default) { ' (Y/n)' } else { ' (y/N)' }))
    if ($a -eq '') { return $default }
    return $a -match '^[yY]'
}
function Done([int]$code) { if (-not $NoPause) { Write-Host ''; Read-Host 'Press Enter to close' | Out-Null }; exit $code }

. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'find-game.ps1')

function Set-Ini([string]$path, [hashtable]$values) {
    $lines = Get-Content $path
    $inCoop = $false; $seen = @{}
    $out = foreach ($line in $lines) {
        if ($line -match '^\[(.+)\]') { $inCoop = $Matches[1] -eq 'Coop' }
        if ($inCoop -and $line -match '^(\w+)=' -and $values.ContainsKey($Matches[1])) { $seen[$Matches[1]] = $true; "$($Matches[1])=$($values[$Matches[1]])"; continue }
        $line
    }
    $missing = $values.Keys | Where-Object { -not $seen[$_] }
    if ($missing) {   # keys an older ini doesn't have: added under [Coop]
        $out = foreach ($line in $out) { $line; if ($line -eq '[Coop]') { foreach ($m in $missing) { "$m=$($values[$m])" } } }
    }
    Set-Content $path $out -Encoding ASCII
}

function New-Password { -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 16 | ForEach-Object { [char]$_ }) }

try {
    $ver = (Get-Content (Join-Path $Here 'VERSION.txt') -ErrorAction SilentlyContinue) -join ''
    Write-Host "RDR2 Co-op Community Fixes $ver (unofficial) - installer" -ForegroundColor White
    Say 'Story mode only. Never use mods in Red Dead Online (ScriptHookRDR2 closes the game if you try).'
    if (-not (Test-Path (Join-Path $Files 'RDR2Coop.asi'))) { throw "The 'files' folder is missing next to this script: unpack the whole zip first, then run Install.bat from the unpacked folder." }

    Step 'Finding Red Dead Redemption 2'
    if (-not $GameDir) {
        $games = @(Find-Game)
        if ($games.Count -eq 1) { $GameDir = $games[0] }
        elseif ($games.Count -gt 1) {
            for ($i = 0; $i -lt $games.Count; $i++) { Say "  $($i + 1). $($games[$i])" }
            $GameDir = $games[[int](Ask 'Which one?' '1') - 1]
        }
        else { $GameDir = Ask 'Game not found. Paste the folder that has RDR2.exe in it' }
    }
    if (-not (Test-Path (Join-Path $GameDir 'RDR2.exe'))) { throw "No RDR2.exe in '$GameDir'." }
    Say "  $GameDir" 'Green'
    $gv = (Get-Item (Join-Path $GameDir 'RDR2.exe')).VersionInfo.FileVersion
    if ($gv -and $gv -ne $GameVersion) { Say "  Game version ${gv}: the mod is made for $GameVersion. It may still work; if it doesn't, that's why." 'Yellow' }
    if (Get-Process RDR2 -ErrorAction SilentlyContinue) { throw 'Red Dead Redemption 2 is running. Close it, then run Install.bat again.' }

    if (-not $SkipSaveBackup) {
        Step 'Backing up your saves'
        $profiles = $ProfilesDir
        if (Test-Path $profiles) {
            $bak = "$profiles-backup-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
            Copy-Item $profiles $bak -Recurse
            Say "  Copied to $bak" 'Green'
        }
        else { Say '  No saves found (that folder is made when you first save): nothing to back up.' }
    }

    Step 'ScriptHookRDR2 (the mod loader)'
    if ((Test-Path (Join-Path $GameDir 'ScriptHookRDR2.dll')) -and (Test-Path (Join-Path $GameDir 'dinput8.dll'))) { Say '  Already installed.' 'Green' }
    else {
        $dl = Join-Path $env:USERPROFILE 'Downloads'
        $zip = Join-Path $dl $ShrZip
        if (-not (Test-Path $zip)) {
            Say "  Its author doesn't allow it to be bundled, so download it yourself (it's free):"
            Say "  1. Your browser opens $ShrPage"
            Say '  2. Click Download and save the zip in your Downloads folder (keep its name).'
            Start-Process $ShrPage
            while (-not (Test-Path $zip)) {
                $a = Read-Host "  Press Enter once $ShrZip is in Downloads (or type a different path to the zip)"
                if ($a -and (Test-Path $a.Trim('"'))) { $zip = $a.Trim('"') }
            }
        }
        $h = (Get-FileHash $zip -Algorithm SHA256).Hash
        if ($h -ne $ShrSha256) { throw "That ScriptHookRDR2 zip isn't the expected file (SHA-256 $h). Download it again from $ShrPage." }
        Say '  Download checked (SHA-256 matches).' 'Green'
        $tmp = Join-Path $env:TEMP ('shr-' + [guid]::NewGuid().ToString('N'))
        Expand-Archive $zip -DestinationPath $tmp
        foreach ($f in 'dinput8.dll', 'ScriptHookRDR2.dll') {
            $src = Get-ChildItem $tmp -Recurse -File -Filter $f | Select-Object -First 1
            if (-not $src) { throw "$f isn't in the ScriptHookRDR2 zip." }
            $dst = Join-Path $GameDir $f
            if ((Test-Path $dst) -and -not (Test-Path "$dst.before-coop")) { Copy-Item $dst "$dst.before-coop" }   # another mod's loader: kept
            Copy-Item $src.FullName $dst -Force
        }
        Remove-Item $tmp -Recurse -Force
        Say '  Installed dinput8.dll and ScriptHookRDR2.dll (not its sample trainer).' 'Green'
    }

    Step 'Installing the co-op mod'
    $old = Join-Path $GameDir 'scripts\RDR2Coop.dll'
    if (Test-Path $old) { Move-Item $old "$old.old" -Force; Say '  An older copy (scripts\RDR2Coop.dll) was renamed to .old.' }
    $shdn = Join-Path $GameDir 'ScriptHookRDRDotNet.asi'
    if (Test-Path $shdn) { Move-Item $shdn "$shdn.off" -Force; Say '  ScriptHookRDRDotNet.asi switched off (.off): the co-op loader runs your scripts mods instead.' }
    Copy-Item (Join-Path $Files 'RDR2Coop.asi') $GameDir -Force
    Copy-Item (Join-Path $Files 'RDR2Coop') $GameDir -Recurse -Force
    Get-ChildItem (Join-Path $GameDir 'RDR2Coop') -Recurse -File | Unblock-File   # drop the "downloaded from the internet" mark from these files only
    Unblock-File (Join-Path $GameDir 'RDR2Coop.asi')
    New-Item -ItemType Directory -Force (Join-Path $GameDir 'scripts') | Out-Null
    $ini = Join-Path $GameDir 'scripts\RDR2Coop.ini'
    $fresh = -not (Test-Path $ini)
    if ($fresh) { Copy-Item (Join-Path $Files 'scripts\RDR2Coop.ini') $ini }
    Say '  Done.' 'Green'

    $starter = Join-Path $Files 'starter-save\SRDR30000'
    if (Test-Path $starter) {
        Step 'A save past Chapter 1'
        # The profile the game uses now: the account folder (8 hex digits) whose files changed last.
        $active = $null
        if (Test-Path $ProfilesDir) {
            $active = Get-ChildItem $ProfilesDir -Directory | Where-Object { $_.Name -match '^[0-9A-Fa-f]{8}$' } |
                Sort-Object { $f = Get-ChildItem $_.FullName -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1; if ($f) { $f.LastWriteTime } else { [datetime]::MinValue } } -Descending |
                Select-Object -First 1
        }
        if (-not $active) {
            Say "  RDR2 hasn't made your profile folder yet. Start the game once (to the main menu), close it, then run Install.bat again for the starter save." 'Yellow'
        }
        else {
            $titles = @(Get-ChildItem $active.FullName -File | Where-Object { $_.Name -match '^SRDR3\d{4}$' } | ForEach-Object { Get-SaveTitle $_.FullName } | Where-Object { $_ })
            $past = @($titles | Where-Object { $_ -notmatch $Chapter1 }).Count -gt 0
            if ($past) { Say '  You already have a save past Chapter 1.' 'Green' }
            else { Say "  None of your saves is past Chapter 1 (the snowy mountains), and you can't join a friend from there." }
            $want = if ($StarterSave) { $StarterSave -eq 'yes' } else { YesNo '  Add a starter save at the start of Chapter 2 (Horseshoe Overlook) in an empty slot? Your own saves stay as they are.' (-not $past) }
            if ($want) {
                $slot = 0..14 | ForEach-Object { 'SRDR3{0:D4}' -f $_ } | Where-Object { -not (Test-Path (Join-Path $active.FullName $_)) } | Select-Object -First 1
                if (-not $slot) { Say '  All 15 manual save slots are used: delete or move one, then run Install.bat again.' 'Yellow' }
                else {
                    $to = Join-Path $active.FullName $slot
                    Copy-Item $starter $to
                    Unblock-File $to
                    Say "  Added as $slot. In the game: Story > Load Game > 'Eastward Bound (7.2%)'." 'Green'
                    Say '  (Save by HolkHugar88, Nexus Mods mod 1822, shared with permission: see files\starter-save\CREDITS.txt.)'
                }
            }
        }
    }

    Step 'Your settings'
    $change = $fresh -or $Mode -or (YesNo '  You already have co-op settings. Change them?' $false)
    $hosting = $false; $shownPassword = $null
    if ($change) {
        if (-not $Name) { $Name = Ask '  Your name (shown to the others)' $env:USERNAME }
        if (-not $Mode) { $Mode = if (YesNo '  Will you HOST the game? (No = you join a friend)' $false) { 'host' } else { 'join' } }
        if (-not $Network) { $Network = if (YesNo '  Are you playing over Tailscale (or on the same home network)?' $true) { 'private' } else { 'internet' } }
        $v = @{ Name = $Name; Port = "$Port"; UpdateCheck = 'No' }
        if ($Mode -eq 'host') {
            $hosting = $true
            if (-not $Password) { $Password = New-Password }
            $v.RunServer = 'Yes'; $v.PreferHost = 'Yes'; $v.Public = 'No'; $v.Server = ''; $v.Password = $Password
            $v.UPnP = if ($Network -eq 'private') { 'No' } else { 'Yes' }   # Tailscale: no router port opened
            $shownPassword = $Password
        }
        else {
            if (-not $Server) { $Server = Ask $(if ($Network -eq 'private') { "  The host's Tailscale address (100.x.x.x, they see it in Tailscale)" } else { "  The host's address" }) }
            if (-not $Password) { $Password = Ask "  The host's room password" }
            $v.RunServer = 'No'; $v.PreferHost = 'No'; $v.Server = $Server; $v.Password = $Password; $v.UPnP = 'No'
        }
        Set-Ini $ini $v
        Say "  Saved in $ini" 'Green'
    }
    else { $hosting = (Select-String -Path $ini -Pattern '^RunServer=y' -Quiet) }

    if ($hosting -and -not $NoFirewall) {
        Step 'Windows Firewall'
        $exists = $false
        try { $exists = [bool](Get-NetFirewallRule -DisplayName $FirewallRule -ErrorAction Stop) } catch { }
        if ($exists) { Say '  The rule is already there.' 'Green' }
        elseif (YesNo "  Let your friends reach your game: add a firewall rule for RDR2.exe on UDP $Port? (Windows asks for admin rights)" $true) {
            $exe = Join-Path $GameDir 'RDR2.exe'
            $cmd = "New-NetFirewallRule -DisplayName '$FirewallRule' -Direction Inbound -Action Allow -Protocol UDP -LocalPort $Port -Program '$($exe -replace "'", "''")' -Profile Any | Out-Null"
            try { Start-Process powershell -Verb RunAs -Wait -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', $cmd; Say '  Added.' 'Green' }
            catch { Say '  Skipped (no admin rights given). Windows will ask the first time you host: click Allow.' 'Yellow' }
        }
    }

    Step 'All set'
    if ($hosting) {
        $ts = $null
        $tsExe = @((Get-Command tailscale -ErrorAction SilentlyContinue).Source, "$env:ProgramFiles\Tailscale\tailscale.exe") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
        if ($tsExe) { try { $ts = (& $tsExe ip -4 2>$null | Select-Object -First 1) } catch { } }
        Say '  Tell your friend:' 'White'
        Say "    Address:  $(if ($ts -match '^100\.') { $ts } elseif ($Network -eq 'private') { 'your Tailscale address (100.x.x.x: open Tailscale, sign in, it is shown there)' } else { 'shown in the co-op menu (F10 twice) once you host' })"
        Say "    Port:     $Port"
        if ($shownPassword) { Say "    Password: $shownPassword"; try { Set-Clipboard $shownPassword; Say '    (the password is on your clipboard)' } catch { } }
        else { Say '    Password: the Password= line in scripts\RDR2Coop.ini' }
    }
    Say '  Start RDR2, load a story save that is past Chapter 1, and press F10 twice for the co-op menu.' 'White'
    Say '  Everyone in the game needs this same build. Problems: send scripts\RDR2Coop.log from the game folder.'
    Done 0
}
catch {
    Write-Host ''
    Write-Host "Install stopped: $($_.Exception.Message)" -ForegroundColor Red
    Done 1
}
