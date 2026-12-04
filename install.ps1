$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

& cmd /c "$root\build.bat"
if ($LASTEXITCODE -ne 0) { throw "build failed" }

$dest = Join-Path $env:LOCALAPPDATA 'DuoHdrTray'
New-Item -ItemType Directory -Force -Path $dest | Out-Null

# stop running instance (must release exe lock)
Get-Process -Name 'DuoHdrTray' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

$exeDst = Join-Path $dest 'DuoHdrTray.exe'
$copied = $false
for ($i = 0; $i -lt 8; $i++) {
  try {
    Copy-Item -Force (Join-Path $root 'bin\DuoHdrTray.exe') $exeDst
    $copied = $true
    break
  } catch {
    Get-Process -Name 'DuoHdrTray' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
  }
}
if (-not $copied) { throw "cannot replace $exeDst (file in use)" }

$cfg = Join-Path $dest 'config.ini'
if (-not (Test-Path $cfg)) {
  @"
# DuoHdrTray
Mode=UpperOn
AutoApply=1
"@ | Set-Content -Path $cfg -Encoding UTF8
}

$startup = [Environment]::GetFolderPath('Startup')
$lnkPath = Join-Path $startup 'DuoHdrTray.lnk'
$w = New-Object -ComObject WScript.Shell
$sc = $w.CreateShortcut($lnkPath)
$sc.TargetPath = Join-Path $dest 'DuoHdrTray.exe'
$sc.WorkingDirectory = $dest
$sc.Description = 'DuoHdrTray'
$sc.Save()

Start-Process (Join-Path $dest 'DuoHdrTray.exe')
Write-Host "Installed to $dest"
Write-Host "Startup: $lnkPath"
