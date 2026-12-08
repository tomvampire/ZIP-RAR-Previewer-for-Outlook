[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$localLow=Join-Path $env:USERPROFILE 'AppData\LocalLow'
Write-Host "=== ZIP/RAR Previewer for Outlook logs ==="
$logs=@(Get-ChildItem -LiteralPath $localLow -Filter 'ZipRar-Previewer-1.0.*-RC1-*.log*' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 3)
if($logs.Count -eq 0){Write-Host 'No release log found.'}
foreach($log in $logs){Write-Host "--- $($log.Name) | $($log.LastWriteTime) ---";Get-Content -LiteralPath $log.FullName -Tail 120}
Write-Host "=== DWG Previewer logs ==="
$dwg=Join-Path $env:LOCALAPPDATA 'DwgPreview\log.txt'
if(Test-Path -LiteralPath $dwg){Get-Content -LiteralPath $dwg -Tail 100}else{Write-Host "DWG log not found at $dwg"}
Write-Host "=== Preview processes ==="
Get-Process OUTLOOK,prevhost,ZipRar.Previewer.Worker -ErrorAction SilentlyContinue |Select-Object Name,Id,StartTime,Responding,Handles,@{N='Threads';E={$_.Threads.Count}},@{N='RAM_MB';E={[Math]::Round($_.WorkingSet64/1MB,1)}}|Format-Table -AutoSize
Write-Host "=== Installed version ==="
$dll=Join-Path $env:ProgramFiles 'ZipRar Previewer for Outlook\ZipRar.Previewer.dll'
if(Test-Path -LiteralPath $dll){[Diagnostics.FileVersionInfo]::GetVersionInfo($dll)|Select-Object FileVersion,ProductVersion;Get-FileHash -LiteralPath $dll -Algorithm SHA256}

$worker=Join-Path $env:ProgramFiles 'ZipRar Previewer for Outlook\Worker\ZipRar.Previewer.Worker.exe'
if(Test-Path -LiteralPath $worker){[Diagnostics.FileVersionInfo]::GetVersionInfo($worker)|Select-Object FileVersion,ProductVersion;Get-FileHash -LiteralPath $worker -Algorithm SHA256}
