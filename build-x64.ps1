[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
if ($env:COMPUTERNAME -ine 'ANPHAN') { throw 'Build on ANPHAN; copy the complete verified package to the target machine.' }
if (-not [Environment]::Is64BitProcess -or $PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell 5.1 x64.' }
$p=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if($p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Build in a normal (non-admin) PowerShell.'}
$sdk=(& dotnet --version | Select-Object -Last 1)
if($LASTEXITCODE -ne 0 -or $sdk -notmatch '^\d+\.' -or [int]($sdk.Split('.')[0]) -lt 8){throw 'Install x64 .NET SDK 8 or newer.'}
$stage=Join-Path $PSScriptRoot 'artifacts\x64'
if(Test-Path -LiteralPath $stage){throw 'Build output exists. Use a fresh extracted copy.'}
$project=Join-Path $PSScriptRoot 'ZipRar.Previewer\ZipRar.Previewer.csproj'
& dotnet build $project -c Release --no-incremental -o $stage
if($LASTEXITCODE -ne 0){throw 'UI build failed.'}
$dll=Join-Path $stage 'ZipRar.Previewer.dll'
if([Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion -ne '1.0.0.0'){throw 'Wrong file version.'}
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
& dotnet restore $worker --force-evaluate -p:NuGetAudit=true -p:NuGetAuditMode=all
if ($LASTEXITCODE -ne 0) { throw 'Worker restore/audit failed.' }
& dotnet build $worker -c Release --no-restore --no-incremental -o $workerOut '-warnAsError:MSB3277'
if ($LASTEXITCODE -ne 0) { throw 'Worker build failed.' }
$exe = Join-Path $workerOut 'ZipRar.Previewer.Worker.exe'
$dll = Join-Path $stage 'ZipRar.Previewer.dll'
foreach ($file in @($exe, ($exe+'.config'), $dll, (Join-Path $workerOut 'pdfium.dll'))) { if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing build file: $file" } }
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion -ne '1.0.0.0') { throw 'Wrong DLL version.' }
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ne '1.0.0.0') { throw 'Wrong Worker version.' }
foreach ($fixture in @('test.zip','test.rar','image.png','image.jpg','image.bmp','sample.pdf','sample.docx','legacy.doc','formatted.doc','sample.xlsx','styled.xlsx','thumbnail-png.dwg','thumbnail-dib.dwg','thumbnail-invalid.dwg','SECURITY')) {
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
[pscustomobject]@{Version='1.0.0-RC1';Files=$rows}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $stage 'build-manifest.json') -Encoding UTF8
Write-Host 'UI, LIFECYCLE AND WORKER SELFTESTS PASSED. No COM registration performed.' -ForegroundColor Green
