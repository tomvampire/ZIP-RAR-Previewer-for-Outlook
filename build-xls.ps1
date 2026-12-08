[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateNotNullOrEmpty()][string]$ComputerName,
    [Parameter(Mandatory=$true)][switch]$ConfirmBuildOnly
)
$ErrorActionPreference='Stop'
if ($ComputerName -ine $env:COMPUTERNAME) { throw "Wrong computer: $env:COMPUTERNAME" }
if (-not $ConfirmBuildOnly) { throw 'Explicit build-only confirmation required. This is not installation or release approval.' }
if (-not (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue)) { throw 'x64 .NET SDK 8 or newer is required. No SDK is installed by this script.' }
if (-not [Environment]::Is64BitProcess -or $PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell 5.1 x64.' }
$p=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if($p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Build in a normal (non-admin) PowerShell.'}
$sdk=(& dotnet --version | Select-Object -Last 1)
if($LASTEXITCODE -ne 0 -or $sdk -notmatch '^\d+\.' -or [int]($sdk.Split('.')[0]) -lt 8){throw 'Install x64 .NET SDK 8 or newer.'}
$stage=Join-Path $PSScriptRoot 'artifacts\x64'
# Preserve incomplete outputs from a failed build; never move a completed build.
$artifacts=Join-Path $PSScriptRoot 'artifacts'
if(Test-Path -LiteralPath $artifacts){
    if(Test-Path -LiteralPath (Join-Path $stage 'build-manifest.json')){throw 'Completed build exists. Use a fresh extracted copy.'}
    $item=Get-Item -LiteralPath $artifacts -Force
    if(-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected artifacts directory. Stop.'}
    $saved=Join-Path $PSScriptRoot ('artifacts-failed-'+[Guid]::NewGuid().ToString('N'))
    Move-Item -LiteralPath $artifacts -Destination $saved
    Write-Host "Previous incomplete build preserved: $saved"
}
$project=Join-Path $PSScriptRoot 'ZipRar.Previewer\ZipRar.Previewer.csproj'
& dotnet build $project -c Release --no-incremental -o $stage
if($LASTEXITCODE -ne 0){throw 'UI build failed.'}
$dll=Join-Path $stage 'ZipRar.Previewer.dll'
if([Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion -ne '1.0.1.0'){throw 'Wrong file version.'}
$identity=[Reflection.AssemblyName]::GetAssemblyName($dll)
if($identity.FullName -cne 'ZipRar.Previewer, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null' -or $identity.ProcessorArchitecture -ne 'Amd64'){throw 'Assembly identity mismatch.'}
$smokeProject=Join-Path $PSScriptRoot 'tests\LifecycleSmoke\LifecycleSmoke.csproj'
$smokeOut=Join-Path $PSScriptRoot 'artifacts\smoke'
& dotnet build $smokeProject -c Release --no-incremental -o $smokeOut
if($LASTEXITCODE -ne 0){throw 'Lifecycle smoke build failed.'}
$test=New-Object Diagnostics.Process
try{
    $test.StartInfo.FileName=Join-Path $smokeOut 'ZipRar.LifecycleSmoke.exe'
    $test.StartInfo.WorkingDirectory=$smokeOut
    $test.StartInfo.UseShellExecute=$false
    if(-not $test.Start()){throw 'Lifecycle smoke did not start.'}
    if(-not $test.WaitForExit(30000)){$test.Kill();throw 'Lifecycle smoke timeout.'}
    if($test.ExitCode -ne 0){throw 'Lifecycle smoke failed.'}
}finally{$test.Dispose()}
$worker=Join-Path $PSScriptRoot 'ZipRar.Previewer.Worker\ZipRar.Previewer.Worker.csproj'
$workerOut=Join-Path $stage 'Worker'
# Preserve old Worker intermediate data outside the project and runtime output.
# --force alone does not guarantee that old package file inventories are discarded.
$workerDir=Split-Path -Parent $worker
$restoreBackup=Join-Path $PSScriptRoot ('worker-intermediates-failed-'+[Guid]::NewGuid().ToString('N'))
foreach($name in @('obj','bin')){
    $oldDir=Join-Path $workerDir $name
    if(Test-Path -LiteralPath $oldDir){
        $item=Get-Item -LiteralPath $oldDir -Force
        if(-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Unexpected Worker intermediate path: $oldDir"}
        if(-not (Test-Path -LiteralPath $restoreBackup)){New-Item -ItemType Directory -Path $restoreBackup | Out-Null}
        Move-Item -LiteralPath $oldDir -Destination (Join-Path $restoreBackup $name)
        Write-Host "Previous Worker $name preserved: $restoreBackup"
    }
}
# Use a fresh project-local package directory, not the global package cache.
$cache=Join-Path $artifacts 'worker-nuget'
$rid='win-x64'
Write-Host "Worker restore: Release / $rid / fresh intermediates / legacy resolver / isolated package cache"
& dotnet restore $worker --runtime $rid --packages $cache --force --force-evaluate --no-http-cache --disable-parallel '-p:Configuration=Release' '-p:RestoreUseLegacyDependencyResolver=true' '-p:NuGetAudit=true' '-p:NuGetAuditMode=all'
if ($LASTEXITCODE -ne 0) { throw 'Worker restore/audit failed.' }
# Validate that the restore contains an actual SharpCompress compile assembly for this RID.
$assetsPath=Join-Path (Split-Path -Parent $worker) 'obj\project.assets.json'
if(-not (Test-Path -LiteralPath $assetsPath -PathType Leaf)){throw 'Worker assets file missing after restore.'}
$assets=Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json
$targets=@($assets.targets.PSObject.Properties | Where-Object {$_.Name -match '/win-x64$'})
if($targets.Count -ne 1){throw "Expected exactly one win-x64 restore target; found $($targets.Count). Inspect $assetsPath"}
$target=$targets[0]
$packageKey='SharpCompress/0.50.12'
$pkg=$target.Value.PSObject.Properties[$packageKey]
$lib=$assets.libraries.PSObject.Properties[$packageKey]
if(-not $pkg -or -not $lib -or -not $pkg.Value.compile -or -not $pkg.Value.runtime){
    Write-Host "Resolved package folders:"; $assets.packageFolders.PSObject.Properties | ForEach-Object {Write-Host $_.Name}
    Write-Host "SharpCompress assets:"; if($pkg){$pkg.Value | ConvertTo-Json -Depth 10 | Write-Host}
    Write-Host "SharpCompress file inventory:"; if($lib){$lib.Value | ConvertTo-Json -Depth 10 | Write-Host}
    throw "SharpCompress compile/runtime assets absent in target $($target.Name). No build or installation. Inspect $assetsPath"
}
$expectedAsset='lib/net48/SharpCompress.dll'
if($expectedAsset -notin @($lib.Value.files)){throw "SharpCompress inventory lacks $expectedAsset. Stop."}
if(-not $pkg.Value.compile.PSObject.Properties[$expectedAsset] -or -not $pkg.Value.runtime.PSObject.Properties[$expectedAsset]){throw "Expected net48 SharpCompress compile/runtime asset not selected. Stop."}
Write-Host 'SharpCompress net48 file inventory and runtime assets verified.'
$compile=@($pkg.Value.compile.PSObject.Properties | Where-Object {$_.Name -match '\.dll$'})
if($compile.Count -eq 0){throw 'SharpCompress package has no compile DLL in resolved target.'}
foreach($c in $compile){
    $file=Join-Path (Join-Path $cache $lib.Value.path) $c.Name
    if(-not (Test-Path -LiteralPath $file -PathType Leaf)){throw "Restored SharpCompress compile DLL missing: $file"}
    Write-Host "SharpCompress compile asset verified: $($c.Name)"
}
$xlsPkg=$target.Value.PSObject.Properties['ExcelDataReader/3.9.0']
if(-not $xlsPkg -or -not $xlsPkg.Value.compile -or -not $xlsPkg.Value.runtime){throw 'ExcelDataReader compile/runtime assets absent.'}
$binlog=Join-Path $artifacts 'worker-build.binlog'
& dotnet build $worker -c Release --runtime $rid --no-restore --no-incremental -o $workerOut "-p:RestorePackagesPath=$cache" '-p:RestoreUseLegacyDependencyResolver=true' '-p:NuGetAudit=true' '-p:NuGetAuditMode=all' '-warnAsError:MSB3277' "-bl:$binlog"
if ($LASTEXITCODE -ne 0) { throw "Worker build failed. Restore assets: $assetsPath. Local diagnostic log: $binlog" }
if(-not (Test-Path -LiteralPath (Join-Path $workerOut 'SharpCompress.dll') -PathType Leaf)){throw 'SharpCompress.dll missing from Worker output.'}
if(-not (Test-Path -LiteralPath (Join-Path $workerOut 'ExcelDataReader.dll') -PathType Leaf)){throw 'ExcelDataReader.dll missing from Worker output.'}
$exe = Join-Path $workerOut 'ZipRar.Previewer.Worker.exe'
$dll = Join-Path $stage 'ZipRar.Previewer.dll'
foreach ($file in @($exe, ($exe+'.config'), $dll, (Join-Path $workerOut 'pdfium.dll'))) { if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing build file: $file" } }
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion -ne '1.0.1.0') { throw 'Wrong DLL version.' }
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ne '1.0.1.0') { throw 'Wrong Worker version.' }
foreach ($fixture in @('test.zip','test.rar','image.png','image.jpg','image.bmp','sample.pdf','sample.docx','legacy.doc','formatted.doc','sample.xlsx','styled.xlsx','legacy.xls','thumbnail-png.dwg','thumbnail-dib.dwg','thumbnail-invalid.dwg','SECURITY')) {
    $mode = '--render-test'; $path = Join-Path $PSScriptRoot "tests\$fixture"
    if ($fixture -in @('test.zip','test.rar')) { $mode = '--selftest' }
    if ($fixture -eq 'SECURITY') { $mode = '--security-test'; $path = Join-Path $PSScriptRoot 'tests' }
    $p = New-Object Diagnostics.Process
    try {
        $p.StartInfo.FileName = $exe; $p.StartInfo.Arguments = "$mode `"$path`""; $p.StartInfo.WorkingDirectory = $workerOut; $p.StartInfo.UseShellExecute = $false
        if (-not $p.Start()) { throw 'Could not start selftest.' }
        if (-not $p.WaitForExit(20000)) { $p.Kill(); throw "Timeout: $fixture" }
        if ($p.ExitCode -ne 0) { throw "Selftest failed: $fixture" }
    } finally { $p.Dispose() }
}
$rows=@(Get-ChildItem -LiteralPath $stage -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
    [pscustomobject]@{Path=$_.FullName.Substring($stage.Length+1);Hash=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}
})
[pscustomobject]@{Version='1.0.1-RC1';Files=$rows}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $stage 'build-manifest.json') -Encoding UTF8
Write-Host 'UI, LIFECYCLE AND WORKER SELFTESTS PASSED. No COM registration performed.' -ForegroundColor Green
