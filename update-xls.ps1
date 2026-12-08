[CmdletBinding()]
param([ValidateSet('Preflight','Apply','Undo')][string]$Mode='Preflight', [Parameter(Mandatory=$true)][string]$ComputerName, [int]$RestorePoint=0, [string]$BackupPath)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Registry-Release.ps1')
Assert-ReleaseAdmin
if($ComputerName -ine $env:COMPUTERNAME){throw 'Wrong computer.'}
$root=$Install; $stage=Join-Path $PSScriptRoot 'artifacts\x64'; $backupRoot=Join-Path $root 'backup'
function Read-Json($p){Get-Content -LiteralPath $p -Raw | ConvertFrom-Json}
function Hash($p){(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash}
function Write-Json($obj,$p){ConvertTo-Json -InputObject $obj -Depth 12 | Set-Content -LiteralPath $p -Encoding UTF8}
function No-Reparse($p){if((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Reparse point: $p"}}
function Assert-Folder($p){if(-not(Test-Path -LiteralPath $p -PathType Container)){throw "Missing directory: $p"};No-Reparse $p}
function Get-Map($files){
    $map=@{}
    foreach($f in @($files)){
        $r=[string]$f.Path
        if($r -notmatch '^(Worker\\([A-Za-z0-9][A-Za-z0-9_.-]*\\)*)?[A-Za-z0-9][A-Za-z0-9_.-]*\.(dll|exe|config|pdb|xml|json|txt)$' -or $r -match '\.\.' -or $r -match '^(install-journal|commit-result|undo-result|build-manifest)\.json$' -or $f.Hash -notmatch '^[A-Fa-f0-9]{64}$' -or $map.ContainsKey($r)){throw "Unexpected manifest path: $r"}
        $map[$r]=[string]$f.Hash
    }
    foreach($r in @('ZipRar.Previewer.dll','Worker\ZipRar.Previewer.Worker.exe','Worker\pdfium.dll','Worker\SharpCompress.dll')){if(-not $map.ContainsKey($r)){throw "Incomplete manifest: $r"}}
    return $map
}
function Assert-Tree($dir,$map,[switch]$Installed,[switch]$Partial,$other){
    Assert-Folder $dir
    $actual=@{}
    foreach($item in Get-ChildItem -LiteralPath $dir -Force){
        No-Reparse $item.FullName
        if($item.PSIsContainer){
            if($Installed -and $item.Name -eq 'backup'){continue}
            if($item.Name -ne 'Worker'){throw "Unexpected directory: $($item.FullName)"}
            foreach($f in Get-ChildItem -LiteralPath $item.FullName -Recurse -Force){No-Reparse $f.FullName;if(-not $f.PSIsContainer){$actual[$f.FullName.Substring($dir.Length+1)]=Hash $f.FullName}}
        }else{
            if($Installed -and $item.Name -in @('install-journal.json','commit-result.json','undo-result.json')){continue}
            if(-not $Installed -and $item.Name -eq 'build-manifest.json'){continue}
            $actual[$item.Name]=Hash $item.FullName
        }
    }
    foreach($r in $actual.Keys){
        if($map.ContainsKey($r) -and $actual[$r] -ceq $map[$r]){continue}
        if($Partial -and $other.ContainsKey($r) -and $actual[$r] -ceq $other[$r]){continue}
        throw "Unexpected file or SHA256: $dir\$r"
    }
    if(-not $Partial){foreach($r in $map.Keys){if(-not $actual.ContainsKey($r)){throw "Missing file: $dir\$r"}}}
}
function Assert-Registration {
    foreach($e in @(Get-Plan)){if(-not(Same-Reg (Read-Reg $Lm $e.Path $e.Name) $e)){throw "Own registration changed: $($e.Path) / $($e.Name)"}}
    foreach($ext in @('.zip','.rar')){if((Read-Reg $Cr "$ext\shellex\$Iid").Value -ine $ReleaseClsid){throw "Effective mapping mismatch: $ext"}}
}
function Assert-Versions($dir,$version){
    foreach($r in @('ZipRar.Previewer.dll','Worker\ZipRar.Previewer.Worker.exe')){
        $p=Join-Path $dir $r
        if([Diagnostics.FileVersionInfo]::GetVersionInfo($p).FileVersion -ne $version){throw "Wrong file version: $p"}
        $id=[Reflection.AssemblyName]::GetAssemblyName($p)
        if($id.ProcessorArchitecture -ne 'Amd64' -or $id.Version.ToString() -ne '1.0.0.0' -or $id.Name -cne [IO.Path]::GetFileNameWithoutExtension($p)){throw "Assembly identity mismatch: $p"}
        if($id.FullName -cne ($id.Name+', Version=1.0.0.0, Culture=neutral, PublicKeyToken=null')){throw "Assembly identity mismatch: $p"}
    }
}
function Test-Worker($dir,[bool]$xls){
    $exe=Join-Path $dir 'Worker\ZipRar.Previewer.Worker.exe'
    $fixtures=@('test.zip','test.rar','sample.pdf','sample.xlsx','styled.xlsx','sample.docx','legacy.doc','formatted.doc','thumbnail-png.dwg','SECURITY')
    if($xls){$fixtures+= 'legacy.xls'}
    foreach($f in $fixtures){
        $arg='--render-test';$path=Join-Path $PSScriptRoot "tests\$f"
        if($f -in @('test.zip','test.rar')){$arg='--selftest'}
        if($f -eq 'SECURITY'){$arg='--security-test';$path=Join-Path $PSScriptRoot 'tests'}
        $p=New-Object Diagnostics.Process
        try{$p.StartInfo.FileName=$exe;$p.StartInfo.Arguments="$arg `"$path`"";$p.StartInfo.WorkingDirectory=Split-Path -Parent $exe;$p.StartInfo.UseShellExecute=$false
            if(-not $p.Start()){throw "Selftest start failed: $f"}
            if(-not $p.WaitForExit(30000)){$p.Kill();throw "Selftest timeout: $f"}
            if($p.ExitCode -ne 0){throw "Selftest failed: $f"}
        }finally{$p.Dispose()}
    }
}
function Copy-Tree($from,$to,$map){
    New-Item -ItemType Directory -Path $to | Out-Null
    foreach($r in $map.Keys){$p=Join-Path $to $r;$parent=Split-Path -Parent $p;if(-not(Test-Path -LiteralPath $parent)){New-Item -ItemType Directory -Path $parent | Out-Null};Copy-Item -LiteralPath (Join-Path $from $r) -Destination $p}
    Assert-Tree $to $map
}
function Assert-Unlocked($map){
    foreach($r in $map.Keys){$p=Join-Path $root $r;if(Test-Path -LiteralPath $p){$stream=[IO.File]::Open($p,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$stream.Dispose()}}
}
function Restore-Old($folder,$old,$new){
    $original=Join-Path $folder 'old';Assert-Tree $original $old;Assert-Tree $root $old -Installed -Partial -other $new
    Assert-Unlocked $new;Assert-Unlocked $old
    $hold=Join-Path $folder ('undo-'+[Guid]::NewGuid().ToString('N'));New-Item -ItemType Directory -Path $hold | Out-Null
    foreach($r in ((@($new.Keys)+@($old.Keys)) | Sort-Object -Unique)){
        $dest=Join-Path $root $r
        if($old.ContainsKey($r) -and (Test-Path -LiteralPath $dest) -and (Hash $dest) -ceq $old[$r]){continue}
        if(Test-Path -LiteralPath $dest){$saved=Join-Path $hold ([Guid]::NewGuid().ToString('N')+'-'+[IO.Path]::GetFileName($r));[IO.File]::Move($dest,$saved)}
        if($old.ContainsKey($r)){Copy-Item -LiteralPath (Join-Path $original $r) -Destination $dest}
    }
    Assert-Tree $root $old -Installed;Assert-Versions $root '1.0.0.0';Assert-Registration
}
Assert-Folder $root;Assert-Folder $backupRoot;Assert-Registration
$installJournal=Read-Json (Join-Path $root 'install-journal.json')
$commit=Read-Json (Join-Path $root 'commit-result.json')
if($installJournal.Version -cne '1.0.0-RC1' -or $installJournal.Computer -ine $ComputerName -or $installJournal.Clsid -ine $ReleaseClsid -or $installJournal.Appid -ine $ReleaseAppid -or $commit.Status -cne 'COMMITTED' -or $commit.Computer -ine $ComputerName){throw 'RC1 baseline journal mismatch.'}
$old=Get-Map $installJournal.Files
$protected=Get-ProtectedState
if($Mode -eq 'Undo'){
    if(-not $BackupPath){throw 'Specify BackupPath from Apply output.'}
    $folder=[IO.Path]::GetFullPath($BackupPath)
    if((Split-Path -Parent $folder) -ine $backupRoot -or (Split-Path -Leaf $folder) -notmatch '^update-101-[0-9a-f]{32}$'){throw 'Invalid backup location.'}
    Assert-Folder $folder
    $j=Read-Json (Join-Path $folder 'update-journal.json')
    if($j.Computer -ine $ComputerName -or $j.Version -cne '1.0.1-RC1'){throw 'Update journal mismatch.'}
    $new=Get-Map $j.NewFiles
    Restore-Old $folder $old $new
    Test-Worker $root $false
    if((Get-ProtectedState) -cne $protected){throw 'Measured registry changed; investigate.'}
    Write-Host 'ROLLBACK TO RC1 PASSED. Measured registry unchanged.' -ForegroundColor Green;return
}
Assert-Tree $root $old -Installed;Assert-Versions $root '1.0.0.0';Assert-Unlocked $old
$m=Read-Json (Join-Path $stage 'build-manifest.json')
if($m.Version -cne '1.0.1-RC1'){throw 'Wrong new manifest version.'}
$new=Get-Map $m.Files
Assert-Tree $stage $new;Assert-Versions $stage '1.0.1.0'
if(-not $new.ContainsKey('Worker\ExcelDataReader.dll')){throw 'XLS dependency missing.'}
# Existing third-party DLLs must remain identical. New runtime dependency files limited to the XLS reader and its ValueTuple dependency.
foreach($r in $old.Keys){
    if(-not $new.ContainsKey($r)){throw "Removed baseline runtime file: $r"}
    if($r -match '^Worker\\.*\.dll$' -and $old[$r] -cne $new[$r]){throw "Existing dependency changed: $r"}
}
foreach($r in $new.Keys){if(-not $old.ContainsKey($r) -and $r -notmatch '^Worker\\(ExcelDataReader|System\.ValueTuple)\.(dll|xml|pdb)$'){throw "Unexpected new file: $r"}}
if($Mode -eq 'Preflight'){Write-Host 'XLS UPDATE PREFLIGHT PASSED. No writes.' -ForegroundColor Green;return}
$rp=@(Get-ComputerRestorePoint | Where-Object {$_.SequenceNumber -eq $RestorePoint})
if($rp.Count -ne 1 -or $rp[0].Description -ne 'ZipRar Before XLS Update'){throw 'Create a manual restore point named ZipRar Before XLS Update.'}
$created=if($rp[0].CreationTime -is [DateTime]){$rp[0].CreationTime}else{[Management.ManagementDateTimeConverter]::ToDateTime([string]$rp[0].CreationTime)}
if($created -lt (Get-Date).AddHours(-2) -or $created -gt (Get-Date).AddMinutes(2)){throw 'Restore point must be within the last 2 hours.'}
$folder=Join-Path $backupRoot ('update-101-'+[Guid]::NewGuid().ToString('N'));New-Item -ItemType Directory -Path $folder | Out-Null
Write-Host "BackupPath: $folder"
Copy-Tree $root (Join-Path $folder 'old') $old
Copy-Tree $stage (Join-Path $folder 'new') $new
Write-Json ([pscustomobject]@{Version='1.0.1-RC1';Computer=$ComputerName;RestorePoint=$RestorePoint;NewFiles=@($m.Files);Status='PREPARED'}) (Join-Path $folder 'update-journal.json')
$protected | Set-Content -LiteralPath (Join-Path $folder 'protected-before.json') -Encoding UTF8
# Revalidate immediately before replacing. Stage and replacement backup outside runtime.
Assert-ReleaseAdmin;Assert-Registration;Assert-Tree $root $old -Installed;Assert-Unlocked $old
if((Get-ProtectedState) -cne $protected){throw 'Measured registration changed.'}
try{
    foreach($r in $new.Keys | Sort-Object @{Expression={if($_ -like 'Worker\*'){0}else{1}}}, @{Expression={$_}}){
        if($old.ContainsKey($r) -and $old[$r] -ceq $new[$r]){continue}
        $dest=Join-Path $root $r
        $tmp=Join-Path $folder ('stage-'+[Guid]::NewGuid().ToString('N'));Copy-Item -LiteralPath (Join-Path (Join-Path $folder 'new') $r) -Destination $tmp
        if((Hash $tmp) -cne $new[$r]){throw "Staging SHA256 mismatch: $r"}
        if($old.ContainsKey($r)){
            if((Hash $dest) -cne $old[$r]){throw "Runtime changed: $r"}
            $replace=Join-Path $folder ('replace-'+[Guid]::NewGuid().ToString('N'))
            [IO.File]::Replace($tmp,$dest,$replace)
        }else{[IO.File]::Move($tmp,$dest)}
        if((Hash $dest) -cne $new[$r]){throw "Replacement SHA256 mismatch: $r"}
    }
    Assert-Tree $root $new -Installed;Assert-Versions $root '1.0.1.0';Test-Worker $root $true;Assert-Registration
    if((Get-ProtectedState) -cne $protected){throw 'Measured registration changed.'}
    Write-Json ([pscustomobject]@{Status='COMMITTED';Time=(Get-Date).ToString('o')}) (Join-Path $folder 'result.json')
    Write-Host 'XLS UPDATE COMMITTED. Installed hashes and selftests passed. Outlook testing required.' -ForegroundColor Green
}catch{
    $errorRecord=$_
    try{Restore-Old $folder $old $new;Write-Warning 'Original runtime hashes restored.'}catch{Write-Warning "Rollback incomplete: $_. Keep backup; do not start Outlook."}
    throw $errorRecord
}
