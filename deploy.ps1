[CmdletBinding()]
param([ValidateSet('Inspect','Preflight','Install','UndoPreflight','Undo')][string]$Mode='Preflight', [Parameter(Mandatory=$true)][string]$ComputerName, [int]$RestorePoint=0, [switch]$ConfirmOutlookX64, [switch]$ConfirmReleaseGate)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Registry-Release.ps1')
Assert-ReleaseAdmin
if ($ComputerName -ine $env:COMPUTERNAME) { throw "Wrong computer: $env:COMPUTERNAME" }
$plan=@(Get-Plan)
$allowed=@($Com,"$Com\InprocServer32","$Com\InprocServer32\1.0.0.0",$App)
foreach ($ext in @('.zip','.rar')) { $allowed+=@("$Classes\$ext","$Classes\$ext\shellex","$Classes\$ext\shellex\$Iid") }
$journal=Join-Path $Install 'install-journal.json'
function Write-Json($obj,[string]$path) { ConvertTo-Json -InputObject $obj -Depth 10 | Set-Content -LiteralPath $path -Encoding UTF8 }
function Hash([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
function Check-Tree([string]$dir,$files,[string]$ignore='') {
    if(-not (Test-Path -LiteralPath $dir -PathType Container)){throw "Missing directory: $dir"}
    if((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Reparse point: $dir"}
    $all=@(Get-ChildItem -LiteralPath $dir -Recurse -Force)
    foreach($item in $all){if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Reparse point: $($item.FullName)"}}
    $actual=@($all | Where-Object {-not $_.PSIsContainer -and $_.FullName -ine $ignore})
    if($actual.Count -ne @($files).Count){throw "File count mismatch in $dir"}
    $seen=@{}
    foreach($f in $files){
        $rel=[string]$f.Path
        if(-not $rel -or $rel -match '(^[\\/]|:|(^|[\\/])\.\.?([\\/]|$))' -or $f.Hash -notmatch '^[a-fA-F0-9]{64}$' -or $seen.ContainsKey($rel)){throw "Invalid manifest row: $rel"}
        $seen[$rel]=$true
        $full=[IO.Path]::GetFullPath((Join-Path $dir $rel))
        if(-not $full.StartsWith($dir+'\',[StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $full -PathType Leaf) -or (Hash $full) -cne $f.Hash){throw "Missing or wrong SHA256: $full"}
    }
}
function Check-Versions([string]$dir){
    $dll=Join-Path $dir 'ZipRar.Previewer.dll';$exe=Join-Path $dir 'Worker\ZipRar.Previewer.Worker.exe'
    foreach($f in @($dll,$exe,($exe+'.config'),(Join-Path $dir 'Worker\pdfium.dll'))){if(-not (Test-Path -LiteralPath $f -PathType Leaf)){throw "Missing runtime: $f"}}
    foreach($f in @($dll,$exe)){if([Diagnostics.FileVersionInfo]::GetVersionInfo($f).FileVersion -ne '1.0.0.0'){throw "Version mismatch: $f"}}
    $id=[Reflection.AssemblyName]::GetAssemblyName($dll)
    if($id.FullName -cne 'ZipRar.Previewer, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null' -or $id.ProcessorArchitecture -ne 'Amd64'){throw 'UI assembly identity mismatch.'}
    $workerid=[Reflection.AssemblyName]::GetAssemblyName($exe)
    if($workerid.Name -cne 'ZipRar.Previewer.Worker' -or $workerid.ProcessorArchitecture -ne 'Amd64'){throw 'Worker assembly identity mismatch.'}
}
function Test-Worker([string]$dir){
    # Only bundled synthetic fixtures. Never launch external preview handlers or Office.
    $exe=Join-Path $dir 'Worker\ZipRar.Previewer.Worker.exe'
    foreach($fixture in @('test.zip','test.rar','sample.pdf','sample.xlsx','legacy.doc','formatted.doc','thumbnail-png.dwg')){
        $path=Join-Path $PSScriptRoot "tests\$fixture"
        if(-not (Test-Path -LiteralPath $path -PathType Leaf)){throw "Missing fixture: $fixture"}
        $mode=if($fixture -in @('test.zip','test.rar')){'--selftest'}else{'--render-test'}
        $proc=New-Object Diagnostics.Process
        try{
            $proc.StartInfo.FileName=$exe; $proc.StartInfo.Arguments="$mode `"$path`""; $proc.StartInfo.WorkingDirectory=Split-Path -Parent $exe; $proc.StartInfo.UseShellExecute=$false
            if(-not $proc.Start()){throw "Selftest did not start: $fixture"}
            if(-not $proc.WaitForExit(30000)){ $proc.Kill(); throw "Selftest timeout: $fixture" }
            if($proc.ExitCode -ne 0){throw "Selftest failed: $fixture"}
        }finally{$proc.Dispose()}
    }
}
function Assert-CleanRegistration {
    if(-not (Has-Key $Lm $Ph)){throw 'Machine PreviewHandlers list missing. Do not recreate it; investigate baseline.'}
    foreach($r in @($Lm,$Cu,$Lm32,$Cu32)){
        foreach($key in @($Com,$App,"$Classes\CLSID\$OldClsid","$Classes\AppID\$OldClsid","$Classes\CLSID\$PriorLabClsid","$Classes\AppID\$PriorLabAppid")){
            if(Has-Key $r $key){throw "Existing old/release registration: $key. No changes; inspect before migration."}
        }
        foreach($id in @($ReleaseClsid,$OldClsid,$PriorLabClsid)){if($null -ne (Read-Reg $r $Ph $id)){throw "Existing preview handler: $id. No changes."}}
    }
    foreach($ext in @('.zip','.rar')){
        if(Has-Key $Cu "$Classes\$ext\shellex\$Iid"){throw "Existing per-user archive mapping: $ext"}
        $d=Read-Reg $Cr $ext; $u=Read-Reg $Cu "Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$ext\UserChoice" 'ProgId'
        foreach($key in @($ext,"SystemFileAssociations\$ext",$d.Value,$u.Value) | Where-Object {$_} | Sort-Object -Unique){
            $v=Read-Reg $Cr "$key\shellex\$Iid"; if($null -ne $v){throw "Existing archive mapping: $key -> $($v.Value). No overwrite."}
        }
    }
    foreach($e in $plan){if($null -ne (Read-Reg $Lm $e.Path $e.Name)){throw "Existing planned registry value: $($e.Path) / $($e.Name)"}}
}
if($Mode -in @('UndoPreflight','Undo')){
    if(-not (Test-Path -LiteralPath $journal -PathType Leaf)){throw 'Install journal missing. No automatic removal.'}
    $j=Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
    if($j.Version -cne '1.0.0-RC1' -or $j.Computer -ine $env:COMPUTERNAME -or $j.Clsid -ine $ReleaseClsid -or $j.Appid -ine $ReleaseAppid){throw 'Journal identity mismatch.'}
    foreach($path in $j.MissingPaths){if($path -notin $allowed){throw "Invalid journal path: $path"}}
    foreach($e in $plan){$v=Read-Reg $Lm $e.Path $e.Name;if($null -ne $v -and -not (Same-Reg $v $e)){throw "Ownership conflict: $($e.Path) / $($e.Name)"}}
    if($Mode -eq 'UndoPreflight'){Write-Host 'UNDO PREFLIGHT PASSED. No changes.';return}
    $before=Get-ProtectedState
    Remove-OwnPlan $plan @($j.MissingPaths)
    foreach($e in $plan){if($null -ne (Read-Reg $Lm $e.Path $e.Name)){throw "Own value still present: $($e.Path) / $($e.Name)"}}
    if((Get-ProtectedState) -cne $before){throw 'Measured protected state changed. Preserve backup; investigate.'}
    Write-Json ([pscustomobject]@{Computer=$env:COMPUTERNAME;Time=(Get-Date).ToString('o');Status='UNREGISTERED'}) (Join-Path $Install 'undo-result.json')
    Write-Host 'RELEASE REGISTRATION REMOVED. Other measured registrations unchanged. Files/journal retained; restart and retest.' -ForegroundColor Green
    return
}
if($Mode -eq 'Inspect'){
    if(Test-Path -LiteralPath $Install){throw 'Release installation folder exists. Inspect previous attempt.'}
    Assert-CleanRegistration
    Write-Host 'CLEAN REGISTRATION CHECK PASSED. No writes.' -ForegroundColor Green
    return
}
$stage=Join-Path $PSScriptRoot 'artifacts\x64'; $manifest=Join-Path $stage 'build-manifest.json'
if(-not (Test-Path -LiteralPath $manifest -PathType Leaf)){throw 'Build successfully on ANPHAN and copy the complete package first.'}
$m=Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
if($m.Version -cne '1.0.0-RC1' -or @($m.Files).Count -lt 4){throw 'Wrong or incomplete build manifest.'}
Check-Tree $stage @($m.Files) $manifest
foreach($f in $m.Files){if($f.Path -match '^(backup([\\/]|$)|install-journal\.json$|commit-result\.json$|undo-result\.json$)'){throw "Reserved file path: $($f.Path)"}}
Check-Versions $stage
if(Test-Path -LiteralPath $Install){throw 'Release installation folder exists. Inspect previous attempt; do not overwrite.'}
Assert-CleanRegistration
$missing=@()
foreach($e in $plan){$path=$e.Path;while($path -and -not (Has-Key $Lm $path)){$missing+=$path;$at=$path.LastIndexOf('\');if($at -lt 0){break};$path=$path.Substring(0,$at)}}
$missing=@($missing | Sort-Object -Unique)
foreach($path in $missing){if($path -notin $allowed){throw "Unexpected missing shared parent: $path"}}
$protected=Get-ProtectedState
$plan | Format-Table Path,Name,Value -AutoSize
if($Mode -eq 'Preflight'){Write-Host 'PREFLIGHT PASSED. No writes; no restore point needed.' -ForegroundColor Green;return}
if(-not $ConfirmOutlookX64){throw 'Confirm Outlook Classic x64 before Install.'}
if($env:COMPUTERNAME -ine 'ANPHAN' -and -not $ConfirmReleaseGate){throw 'Complete clean-install RC1 acceptance tests on the test computer before production Install.'}
if($RestorePoint -le 0){throw 'Manual restore point required.'}
$rp=@(Get-ComputerRestorePoint | Where-Object {$_.SequenceNumber -eq $RestorePoint})
if($rp.Count -ne 1 -or $rp[0].Description -ne 'ZipRar Before RC1 Install'){throw 'Restore point missing or wrong description.'}
$created=if($rp[0].CreationTime -is [DateTime]){$rp[0].CreationTime}else{[Management.ManagementDateTimeConverter]::ToDateTime([string]$rp[0].CreationTime)}
if($created -lt (Get-Date).AddHours(-2) -or $created -gt (Get-Date).AddMinutes(2)){throw 'Restore point must be within the last 2 hours.'}
Assert-ReleaseAdmin; Assert-CleanRegistration
if((Get-ProtectedState) -cne $protected){throw 'Preview registration baseline changed. Stop.'}
foreach($path in $missing){if(Has-Key $Lm $path){throw "Registry path appeared: $path"}}
Write-Host "RESTORE POINT VERIFIED: $RestorePoint"
New-Item -ItemType Directory -Path $Install | Out-Null
$backup=Join-Path $Install 'backup'; New-Item -ItemType Directory -Path $backup | Out-Null
Save-PreviewBackup $backup
Write-Json ([pscustomobject]@{Version='1.0.0-RC1';Computer=$env:COMPUTERNAME;Clsid=$ReleaseClsid;Appid=$ReleaseAppid;RestorePoint=$RestorePoint;MissingPaths=$missing;Protected=$protected;Files=@($m.Files);Status='PREPARED'}) $journal
# Copy and verify all files before ANY registration. Install folder is new, not shared.
$runtime=Join-Path $backup 'runtime-staged';New-Item -ItemType Directory -Path $runtime | Out-Null
foreach($f in $m.Files){$target=Join-Path $runtime $f.Path;$parent=Split-Path -Parent $target;if(-not (Test-Path -LiteralPath $parent)){New-Item -ItemType Directory -Path $parent | Out-Null};Copy-Item -LiteralPath (Join-Path $stage $f.Path) -Destination $target}
Check-Tree $runtime @($m.Files);Check-Versions $runtime
foreach($item in (Get-ChildItem -LiteralPath $runtime -Force)){Move-Item -LiteralPath $item.FullName -Destination $Install}
foreach($f in $m.Files){if((Hash (Join-Path $Install $f.Path)) -cne $f.Hash){throw "Installed SHA256 mismatch: $($f.Path)"}}
Check-Versions $Install
Test-Worker $Install
# Final pre-registration checks. No shared registry key recreation.
Assert-ReleaseAdmin;Assert-CleanRegistration
if((Get-ProtectedState) -cne $protected){throw 'Preview registration baseline changed. Stop.'}
foreach($path in $missing){if(Has-Key $Lm $path){throw "Registry path appeared: $path"}}
$written=@()
try{
    foreach($e in $plan){
        if($null -ne (Read-Reg $Lm $e.Path $e.Name)){throw "Concurrent registry modification: $($e.Path)"}
        $k=if($e.Path -ieq $Ph){$Lm.OpenSubKey($Ph,$true)}else{$Lm.CreateSubKey($e.Path)}
        if($null -eq $k){throw "Cannot open key: $($e.Path)"}
        try{$k.SetValue([string]$e.Name,[string]$e.Value,[Microsoft.Win32.RegistryValueKind]::String);$written+=$e}finally{$k.Dispose()}
    }
    foreach($e in $plan){if(-not (Same-Reg (Read-Reg $Lm $e.Path $e.Name) $e)){throw "Registry verification failed: $($e.Path)"}}
    foreach($ext in @('.zip','.rar')){if((Read-Reg $Cr "$ext\shellex\$Iid").Value -ine $ReleaseClsid){throw "Effective mapping mismatch: $ext"}}
    if((Get-ProtectedState) -cne $protected){throw 'Measured protected registrations changed.'}
    foreach($f in $m.Files){if((Hash (Join-Path $Install $f.Path)) -cne $f.Hash){throw "Final hash mismatch: $($f.Path)"}}
    Write-Json ([pscustomobject]@{Computer=$env:COMPUTERNAME;Time=(Get-Date).ToString('o');Status='COMMITTED'}) (Join-Path $Install 'commit-result.json')
    Write-Host 'RC1 INSTALL COMMITTED. Installed worker tests and hashes passed; measured protected registrations unchanged. Outlook runtime tests required.' -ForegroundColor Green
    Write-Host "Journal/backup: $Install"
}catch{
    $original=$_
    try{Remove-OwnPlan $written $missing;Write-Warning 'Own registration rollback attempted. Files and journal retained.'}catch{Write-Warning "Rollback incomplete: $_. Preserve restore point and journal."}
    throw $original
}
