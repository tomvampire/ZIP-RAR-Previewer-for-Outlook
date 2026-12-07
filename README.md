# ZIP/RAR Previewer for Outlook

![Release](https://img.shields.io/badge/release-1.0.0--RC1-blue)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D4)
![Outlook](https://img.shields.io/badge/Outlook-Classic%2064--bit-0078D4)
![Runtime](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)
![Regression](https://img.shields.io/badge/manual%20regression-13%2F13%20passed-22863A)

Preview ZIP and RAR email attachments directly in the Outlook Reading Pane. Browse archive contents, enter an archive password when required, and view supported documents without manually saving or extracting them.

**Current release:** `1.0.0-RC1` · Production regression passed on one Windows 11 / Outlook Classic x64 workstation. This is a release candidate, not a general compatibility certification.

## Features

- Browse ZIP and RAR attachments and preview supported entries in a read-only interface.
- Open supported password-protected archives.
- Scroll through PDF and formatted legacy Word DOC pages.
- Preview basic spreadsheet formatting and switch worksheets.
- Use an isolated worker process for archive parsing and rendering, with cancellation and bounded resource usage.
- No Microsoft Office automation, AutoCAD automation, or delegation to third-party preview handlers.

| Format | Preview capability |
| --- | --- |
| `.zip`, `.rar` | Archive browsing and supported password protection |
| `.pdf` | Continuous page preview via PDFium |
| `.dwg` | Embedded PNG/BMP thumbnail, when available; not a CAD renderer |
| `.doc` | Approximate page layout, supported direct formatting, pagination and text fallback |
| `.docx` | Extracted body text |
| `.xlsx` | Basic formatted grid, cached values and worksheet navigation |
| `.png`, `.jpg`, `.jpeg`, `.bmp` | Image preview |
| `.txt`, `.csv`, `.log`, `.xml`, `.json`, `.ini`, `.md` | Plain-text preview |

### Limitations

DOC preview is not a full Word rendering engine: styles, tables, images, headers, footers and complex layout may not be reproduced. It renders up to 60,000 characters and 60 pages in layout mode. DOCX remains text-only. XLSX formulas are not recalculated; charts, merged cells, and advanced formatting are not fully reproduced. Legacy `.xls` is not supported. Password-protected PDFs and unsupported archive variants may fail to preview. There is no editing, export, or save/extract feature. Size and processing limits apply to protect the preview process.

## Architecture

```mermaid
flowchart TD
    A[Outlook Classic Reading Pane] --> B[COM Preview Handler DLL]
    B --> C[WinForms UI / dedicated STA]
    C <-->|Binary stdin/stdout| D[Separate Archive Worker EXE]
    D --> E[SharpCompress: ZIP and RAR]
    D --> F[PDFium: PDF pages]
    D --> G[Built-in DOC / DOCX / XLSX readers]
    D --> H[Image / DWG thumbnail readers]
```

The handler has its own CLSID and AppID. The installer is designed to register only its own COM identity, PreviewHandlers entry, and ZIP/RAR preview mappings. It checks for conflicts and verifies selected existing preview registrations. Process separation and these checks reduce interference risk; they are not a complete security sandbox or guarantee against hangs.

## Requirements

- Windows x64 with .NET Framework 4.8.
- Microsoft Outlook Classic 64-bit (tested with Office 2019 x64 on Windows 11).
- Windows PowerShell 5.1 x64.
- For source builds: x64 .NET SDK 8 or later; SDK 10.0.404 with the revised build script was used successfully on the reported workstation.
- Administrator privileges for installation/unregistration only; System Protection enabled for installation.

New Outlook, 32-bit Outlook, and other Windows/Office combinations have not been validated.

## Build from source

Open a normal, **non-elevated** Windows PowerShell in a fresh source checkout. Use the revised `build-main-x64-r3.ps1` script (include this file in the repository alongside the original lab-host-restricted `build-x64.ps1`).

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
.\build-main-x64-r3.ps1 -ComputerName $env:COMPUTERNAME -ConfirmBuildOnly
```

The revised script isolates Worker NuGet packages, recreates intermediates, uses the legacy dependency resolver, verifies SharpCompress compile/runtime assets, and preserves the NuGet security audit. It builds both binaries, runs lifecycle and Worker tests, and produces `artifacts\x64\build-manifest.json` with SHA256 hashes. Build does not register COM. If a complete build already exists, use a fresh checkout rather than overwriting it. Stop on any failed test.

## Install

**RC1 safety gate:** Prefer a clean test machine or VM first, including runtime and removal checks. One production workstation has passed the manual regression suite; the separate clean-machine removal/interrupt-recovery tests remain unverified. Do not interpret the production result as approval for every machine.

Before installation, confirm direct PDF, DWG and Office previews and other Outlook add-ins work. Close Outlook and turn off the File Explorer Preview Pane. Use elevated Windows PowerShell 5.1 x64 in the built project directory, under the same Windows account used by Outlook:

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
.\deploy.ps1 -Mode Inspect -ComputerName $env:COMPUTERNAME
.\deploy.ps1 -Mode Preflight -ComputerName $env:COMPUTERNAME
```

Both commands are read-only. Stop if a conflict is detected; do not manually delete existing registry keys or use legacy NTC removal scripts. A previously installed release will also cause these clean-install checks to stop.

After successful checks and acceptance of the RC1 release gate, create a manual restore point using `SystemPropertiesProtection.exe` named exactly `ZipRar Before RC1 Install`. It must be less than two hours old.

```powershell
$rp = Get-ComputerRestorePoint |
    Where-Object Description -eq 'ZipRar Before RC1 Install' |
    Sort-Object SequenceNumber -Descending |
    Select-Object -First 1
if (-not $rp) { throw 'Restore point missing.' }

# Confirm only after validating Outlook x64 and accepting the release gate.
.\deploy.ps1 -Mode Install -ComputerName $env:COMPUTERNAME `
    -RestorePoint $rp.SequenceNumber -ConfirmOutlookX64 -ConfirmReleaseGate
```

The installer verifies the file manifest and installed Worker selftests before committing the COM registration. Expected result: `RC1 INSTALL COMMITTED.` Reopen Outlook and run the regression checklist. Keep the original build, install journal and backups outside version control.

Default installation directory: `C:\Program Files\ZipRar Previewer for Outlook`.

## Usage

1. Open an email with a ZIP or RAR attachment in Outlook Classic.
2. Select the attachment to load the preview in the Reading Pane.
3. Enter the archive password if prompted.
4. Select a supported entry to view it. Use scrolling for PDF/DOC pages and the worksheet navigation controls for XLSX.

For PDF scrolling, click inside the preview first if the pane does not have focus.

## Removal and diagnostics

Close Outlook and the Explorer Preview Pane. From an elevated PowerShell in the source/build directory:

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
.\deploy.ps1 -Mode UndoPreflight -ComputerName $env:COMPUTERNAME
# Continue only if UndoPreflight succeeds.
.\deploy.ps1 -Mode Undo -ComputerName $env:COMPUTERNAME
```

Undo is designed to remove only owned registration values and retain installed files, journals and backups. Restart Windows and retest existing previewers. Do not force-stop shared `prevhost.exe`, import an entire shared registry key, or manually overwrite runtime files. Removal of this RC1 has not yet been tested on Windows; see the test status below.

For diagnostics, run `collect-logs.cmd` (or `collect-logs.ps1` with process-scoped execution policy). It prints release logs, DWG Previewer logs if present, process information, versions and hashes. Review and redact sensitive filenames or paths before sharing diagnostics.

## Validation status

Manual user-reported production regression results, December 2026:

| Test | Result |
| --- | --- |
| Foxit PDF Previewer | PASS |
| Independent DWG Previewer | PASS |
| Direct Word/Excel preview | PASS |
| Other Outlook add-ins | PASS |
| ZIP/RAR browsing | PASS |
| Archive password | PASS |
| PDF inside archive | PASS |
| DWG inside archive | PASS |
| XLSX inside archive | PASS |
| DOC formatted page preview | PASS |
| DOCX inside archive | PASS |
| Repeated switching between archive and direct DWG previews | PASS |
| Windows restart | PASS |

**13/13 reported checks passed.** Extended usage, RC1 unregistration, and interrupted-install recovery have not been validated. See [TEST-CHECKLIST.md](TEST-CHECKLIST.md) for additional acceptance tests.

## Repository structure

```text
ZipRar.Previewer/           # COM handler and WinForms UI
ZipRar.Previewer.Worker/    # Archive parsing and renderers
tests/                     # Bundled test fixtures and lifecycle smoke test
build-main-x64-r3.ps1       # Revised build entry point
build-x64.ps1               # Original restricted build entry point
Registry-Release.ps1       # Registry ownership and safety helpers
deploy.ps1                 # Inspect, preflight, install and undo
collect-logs.cmd           # Diagnostics launcher
collect-logs.ps1           # Diagnostics collection
TEST-CHECKLIST.md          # Acceptance checklist
```

## Dependencies and licensing

The Worker uses [SharpCompress](https://github.com/adamhathcock/sharpcompress) 0.50.12, [PDFium Win32 packages](https://www.nuget.org/packages/bblanchon.PDFium.Win32/160.0.8193) 160.0.8193, and the supporting .NET packages declared in its project file. Their respective licenses apply. No project-level open-source license has been selected; review third-party license and redistribution requirements before making the repository public or distributing binaries.

## Release policy

Keep `1.0.0-RC1` as the current production baseline. Preserve the COM identity and tested binaries. Future changes should be small, independently tested, and reversible. Do not publish a Stable release solely on the basis of a successful build or registry check.
