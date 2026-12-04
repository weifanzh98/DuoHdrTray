$ErrorActionPreference = 'Stop'

Get-Process -Name 'DuoHdrTray' -ErrorAction SilentlyContinue | ForEach-Object {
  try { $_.Kill() } catch {}
}
Start-Sleep -Milliseconds 500

$lnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'DuoHdrTray.lnk'
if (Test-Path $lnk) { Remove-Item -Force $lnk }

$dest = Join-Path $env:LOCALAPPDATA 'DuoHdrTray'
if (Test-Path $dest) {
  Remove-Item -Recurse -Force $dest
  Write-Host "Removed $dest"
} else {
  Write-Host "Nothing to remove at $dest"
}
