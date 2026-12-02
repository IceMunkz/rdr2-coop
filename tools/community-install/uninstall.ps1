# RDR2 Co-op Community Fixes: uninstaller (Uninstall.bat runs this). Removes the co-op mod from the game folder and,
# if you say so, ScriptHookRDR2 and the firewall rule. Your saves and their backups are never touched.
param([string]$GameDir, [switch]$Yes, [switch]$NoPause)
$ErrorActionPreference = 'Stop'
$FirewallRule = 'RDR2 Co-op server'
function Done([int]$code) { if (-not $NoPause) { Write-Host ''; Read-Host 'Press Enter to close' | Out-Null }; exit $code }
function YesNo([string]$q, [bool]$default) {
    if ($Yes) { return $default }
    $a = Read-Host ($q + $(if ($default) { ' (Y/n)' } else { ' (y/N)' }))
    if ([string]::IsNullOrWhiteSpace($a)) { return $default }
    return $a -match '^[yY]'
}
try {
    if (-not $GameDir) {
        . (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'find-game.ps1')
        $GameDir = @(Find-Game) | Select-Object -First 1
        if (-not $GameDir) { $GameDir = Read-Host 'Paste the folder that has RDR2.exe in it' }
    }
    if (-not (Test-Path (Join-Path $GameDir 'RDR2.exe'))) { throw "No RDR2.exe in '$GameDir'." }
    if (Get-Process RDR2 -ErrorAction SilentlyContinue) { throw 'Red Dead Redemption 2 is running. Close it first.' }
    Write-Host "Removing RDR2 Co-op from $GameDir"
    foreach ($p in 'RDR2Coop.asi', 'RDR2Coop') { $t = Join-Path $GameDir $p; if (Test-Path $t) { Remove-Item $t -Recurse -Force; Write-Host "  removed $p" } }
    $ini = Join-Path $GameDir 'scripts\RDR2Coop.ini'
    if ((Test-Path $ini) -and (YesNo '  Also remove your co-op settings (scripts\RDR2Coop.ini)?' $false)) { Remove-Item $ini -Force; Write-Host '  removed scripts\RDR2Coop.ini' }
    if (YesNo '  Also remove ScriptHookRDR2 (dinput8.dll, ScriptHookRDR2.dll)? Other mods may need it.' $false) {
        foreach ($f in 'dinput8.dll', 'ScriptHookRDR2.dll') {
            $t = Join-Path $GameDir $f
            if (Test-Path "$t.before-coop") { Move-Item "$t.before-coop" $t -Force; Write-Host "  $f put back as it was before co-op" }
            elseif (Test-Path $t) { Remove-Item $t -Force; Write-Host "  removed $f" }
        }
    }
    $shdn = Join-Path $GameDir 'ScriptHookRDRDotNet.asi.off'
    if (Test-Path $shdn) { Move-Item $shdn ($shdn -replace '\.off$', '') -Force; Write-Host '  ScriptHookRDRDotNet.asi switched back on' }
    $rule = $null; try { $rule = Get-NetFirewallRule -DisplayName $FirewallRule -ErrorAction Stop } catch { }
    if ($rule -and (YesNo '  Remove the co-op firewall rule? (Windows asks for admin rights)' $true)) {
        try { Start-Process powershell -Verb RunAs -Wait -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', "Remove-NetFirewallRule -DisplayName '$FirewallRule'"; Write-Host '  firewall rule removed' }
        catch { Write-Host '  firewall rule left (no admin rights given)' }
    }
    Write-Host 'Done. Your saves were not touched.' -ForegroundColor Green
    Done 0
}
catch { Write-Host "Uninstall stopped: $($_.Exception.Message)" -ForegroundColor Red; Done 1 }
