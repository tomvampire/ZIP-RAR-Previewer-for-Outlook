# Shared helpers. No registry mutation occurs merely by dot-sourcing this file.
$ReleaseClsid = '{E6C1B624-5DA7-4278-A794-BEA4537C34B6}'
$ReleaseAppid = '{E4C34428-C7EE-40A8-A589-E86801958F32}'
$PriorLabClsid = '{A9C7F10B-26D4-49B7-A81E-813449A2E9FC}'
$PriorLabAppid = '{B6F84397-9094-45E9-B612-2C4ABF0EAD71}'
$OldClsid = '{D4B2E4C1-9F42-4C7E-8B35-7B3E1A2D90F1}'
$ReleaseName = 'ZIP/RAR Previewer for Outlook'
$Ph = 'SOFTWARE\Microsoft\Windows\CurrentVersion\PreviewHandlers'
$Iid = '{8895B1C6-B41F-4C1C-A562-0D564250836F}'
$Classes = 'SOFTWARE\Classes'
$Com = "$Classes\CLSID\$ReleaseClsid"
$App = "$Classes\AppID\$ReleaseAppid"
$Install = Join-Path $env:ProgramFiles 'ZipRar Previewer for Outlook'
$Lm = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine','Registry64')
$Cu = [Microsoft.Win32.RegistryKey]::OpenBaseKey('CurrentUser','Registry64')
$Cr = [Microsoft.Win32.RegistryKey]::OpenBaseKey('ClassesRoot','Registry64')
$Lm32 = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine','Registry32')
$Cu32 = [Microsoft.Win32.RegistryKey]::OpenBaseKey('CurrentUser','Registry32')
function Assert-ReleaseAdmin {
    if (-not [Environment]::Is64BitProcess -or $PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell 5.1 x64.' }
    $p = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run as administrator using the same Windows account as Outlook.' }
    if (Get-Process OUTLOOK,ZipRar.Previewer.Worker -ErrorAction SilentlyContinue) { throw 'Close Outlook and release worker. Close Explorer preview panes. Do not force-stop shared preview hosts.' }
}
function Has-Key($root,[string]$path) { $k=$root.OpenSubKey($path); if ($null -eq $k) { return $false }; $k.Dispose(); return $true }
function Read-Reg($root,[string]$path,[string]$name='') {
    $k=$root.OpenSubKey($path)
    if ($null -eq $k) { return $null }
    try {
        if ($k.GetValueNames() -notcontains $name) { return $null }
        return [pscustomobject]@{Kind=$k.GetValueKind($name).ToString(); Value=$k.GetValue($name,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)}
    } finally { $k.Dispose() }
}
function Add-Plan([string]$path,[string]$name,[string]$value) { [pscustomobject]@{Path=$path; Name=$name; Value=$value} }
function Get-Plan {
    $dll=Join-Path $Install 'ZipRar.Previewer.dll'
    $codebase='file:///'+$dll.Replace('\','/')
    $class='ZipRar.Previewer.COM.ArchivePreviewHandler'
    $assembly='ZipRar.Previewer, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null'
    Add-Plan $Com '' $ReleaseName
    Add-Plan $Com 'DisplayName' $ReleaseName
    Add-Plan $Com 'AppID' $ReleaseAppid
    Add-Plan "$Com\InprocServer32" '' 'mscoree.dll'
    Add-Plan "$Com\InprocServer32" 'ThreadingModel' 'Apartment'
    foreach ($key in @("$Com\InprocServer32", "$Com\InprocServer32\1.0.0.0")) {
        Add-Plan $key 'Class' $class
        Add-Plan $key 'Assembly' $assembly
        Add-Plan $key 'RuntimeVersion' 'v4.0.30319'
        Add-Plan $key 'CodeBase' $codebase
    }
    Add-Plan $App '' $ReleaseName
    Add-Plan $App 'DllSurrogate' 'Prevhost.exe'
    Add-Plan $Ph $ReleaseClsid $ReleaseName
    foreach ($ext in @('.zip','.rar')) { Add-Plan "$Classes\$ext\shellex\$Iid" '' $ReleaseClsid }
}
function Same-Reg($actual,$entry) { return ($null -ne $actual -and $actual.Kind -eq 'String' -and $actual.Value -ceq $entry.Value) }
function Get-ProtectedState {
    $rows = @()
    foreach ($h in @(@{N='HKLM64';R=$Lm},@{N='HKCU64';R=$Cu},@{N='HKLM32';R=$Lm32},@{N='HKCU32';R=$Cu32})) {
        $k=$h.R.OpenSubKey($Ph)
        if ($null -ne $k) {
            try { foreach ($n in ($k.GetValueNames() | Sort-Object)) { if ($n -ine $ReleaseClsid) { $v=Read-Reg $h.R $Ph $n; $rows += [pscustomobject]@{Hive=$h.N;Path=$Ph;Name=$n;Kind=$v.Kind;Value=$v.Value} } } } finally {$k.Dispose()}
        }
    }
    foreach ($ext in @('.pdf','.dwg','.doc','.docx','.xls','.xlsx','.ppt','.pptx','.png','.jpg','.txt')) {
        $d=Read-Reg $Cr $ext; $u=Read-Reg $Cu "Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\$ext\UserChoice" 'ProgId'
        foreach ($p in @($ext,"SystemFileAssociations\$ext",$d.Value,$u.Value) | Where-Object {$_} | Sort-Object -Unique) {
            $v=Read-Reg $Cr "$p\shellex\$Iid"
            $rows += [pscustomobject]@{Hive='HKCR64';Path="$p\shellex\$Iid";Name='';Kind=$v.Kind;Value=$v.Value}
        }
    }
    return (ConvertTo-Json -InputObject @($rows) -Depth 8 -Compress)
}
function Save-PreviewBackup([string]$folder) {
    foreach ($h in @(@{N='HKLM';R=$Lm},@{N='HKCU';R=$Cu})) {
        foreach ($path in @($Ph,"$Classes\.zip\shellex\$Iid","$Classes\.rar\shellex\$Iid")) {
            if (Has-Key $h.R $path) {
                $file=Join-Path $folder ($h.N+'-'+($path -replace '[^a-zA-Z0-9.]','_')+'.reg')
                & reg.exe export "$($h.N)\$path" $file /y | Out-Null
                if ($LASTEXITCODE -ne 0) { throw "Registry export failed: $path" }
            }
        }
    }
    Get-ProtectedState | Set-Content -LiteralPath (Join-Path $folder 'protected-before.json') -Encoding UTF8
}
function Remove-OwnPlan($plan,$missingPaths) {
    # Preflight first: do not overwrite any value changed by another installer/user.
    foreach ($e in $plan) { $v=Read-Reg $Lm $e.Path $e.Name; if ($null -ne $v -and -not (Same-Reg $v $e)) { throw "Ownership conflict; no removal performed: $($e.Path) / $($e.Name)" } }
    foreach ($e in $plan) {
        $k=$Lm.OpenSubKey($e.Path,$true)
        if ($null -ne $k) { try { $v=Read-Reg $Lm $e.Path $e.Name; if (Same-Reg $v $e) { $k.DeleteValue([string]$e.Name,$false) } } finally {$k.Dispose()} }
    }
    foreach ($path in ($missingPaths | Sort-Object -Unique | Sort-Object Length -Descending)) {
        $k=$Lm.OpenSubKey($path)
        if ($null -eq $k) { continue }
        try { $empty=($k.ValueCount -eq 0 -and $k.SubKeyCount -eq 0) } finally {$k.Dispose()}
        if ($empty) { $Lm.DeleteSubKey([string]$path,$false) }
    }
}
