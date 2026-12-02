# Finds Red Dead Redemption 2's folder (Steam libraries, Rockstar Games Launcher, Epic): used by install.ps1 and uninstall.ps1.
function Find-Game {
    $found = New-Object System.Collections.Generic.List[string]
    $steam = $null
    foreach ($k in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam') {
        try { $v = Get-ItemProperty $k -ErrorAction Stop; if ($v.SteamPath) { $steam = $v.SteamPath } elseif ($v.InstallPath) { $steam = $v.InstallPath } } catch { }
        if ($steam) { break }
    }
    if ($steam) {
        $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
        $libs = @($steam)
        if (Test-Path $vdf) { $libs += Select-String -Path $vdf -Pattern '"path"\s+"([^"]+)"' | ForEach-Object { $_.Matches[0].Groups[1].Value -replace '\\\\', '\' } }
        foreach ($l in $libs) { $found.Add((Join-Path $l 'steamapps\common\Red Dead Redemption 2')) }
    }
    foreach ($k in 'HKLM:\SOFTWARE\WOW6432Node\Rockstar Games\Red Dead Redemption 2', 'HKLM:\SOFTWARE\Rockstar Games\Red Dead Redemption 2') {
        try { $v = Get-ItemProperty $k -ErrorAction Stop; if ($v.InstallFolder) { $found.Add($v.InstallFolder) } } catch { }
    }
    $epic = 'C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests'
    if (Test-Path $epic) {
        Get-ChildItem $epic -Filter *.item -ErrorAction SilentlyContinue | ForEach-Object {
            try { $j = Get-Content $_.FullName -Raw | ConvertFrom-Json; if ($j.InstallLocation) { $found.Add($j.InstallLocation) } } catch { }
        }
    }
    $found.Add("$env:ProgramFiles\Rockstar Games\Red Dead Redemption 2")
    return $found | Where-Object { $_ -and (Test-Path (Join-Path $_ 'RDR2.exe')) } | Select-Object -Unique
}
