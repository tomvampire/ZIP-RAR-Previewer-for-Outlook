# ZIP/RAR Previewer for Outlook

![Release](https://img.shields.io/badge/release-1.0.1--RC1-blue)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D4)
![Runtime](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)
![Regression](https://img.shields.io/badge/manual%20regression-13%2F13%20passed-22863A)

Preview ZIP and RAR email attachments directly in the Microsoft Outlook Classic Reading Pane. Browse archives, enter an archive password when required, and preview supported entries without manually extracting them.

**Current release: `v1.0.1-rc1` — Legacy XLS Support.** All 13 reported manual regression checks passed on one production Windows 11 / Outlook Classic x64 workstation, including restart. This is a release candidate, not a general compatibility certification.

> This release is an **in-place update to a verified 1.0.0-RC1 installation**, not a standalone clean installer. For a new machine, first install and validate [v1.0.0-rc1](../../releases/tag/v1.0.0-rc1), then apply this update. Do not run the old installer against a 1.0.1 manifest.

## Features

- Read-only archive browsing, including supported password-protected ZIP/RAR files.
- PDF and legacy DOC continuous page preview.
- XLS and XLSX worksheet navigation with cached values; no formula recalculation.
- Independent worker process, cancellation and bounded preview resources.
- No Office automation, AutoCAD automation or delegation to other preview handlers.

| Format | Preview |
| --- | --- |
| ZIP / RAR | Archive contents and supported archive passwords |
| PDF | Continuous pages via PDFium |
| DWG | Embedded PNG/BMP thumbnail when present, not full CAD rendering |
| DOC | Approximate formatted pages and text fallback |
| DOCX | Extracted body text |
| XLS | Binary Excel workbook, basic grid, numbers, percentages and dates (new) |
| XLSX | Basic formatted worksheet grid |
| PNG / JPG / JPEG / BMP | Image preview |
| TXT / CSV / LOG / XML / JSON / INI / MD | Plain text |

## Architecture

```mermaid
flowchart TD
    A[Outlook Classic Reading Pane] --> B[COM Preview Handler DLL]
    B --> C[WinForms UI / dedicated STA]
    C <-->|Binary stdin/stdout| D[Separate Archive Worker EXE]
    D --> E[SharpCompress: ZIP / RAR]
    D --> F[PDFium: PDF pages]
    D --> G[Built-in DOC / DOCX / XLSX readers]
    D --> H[ExcelDataReader: XLS]
    D --> I[Image / DWG thumbnail readers]
```

The update preserves the registered CLSID, AppID, assembly identity (1.0.0.0) and installation path. File versions are 1.0.1.0. The update does not write COM or preview-handler registry entries. Process separation reduces interference risk but does not constitute a complete security sandbox.

## Requirements

- Windows x64, .NET Framework 4.8, Outlook Classic 64-bit (Office 2019 x64 tested on Windows 11).
- Windows PowerShell 5.1 x64.
- A verified installed 1.0.0-RC1 baseline, including its original install journal and backup directory.
- For source builds: x64 .NET SDK 8 or later (SDK 10.0.404 was used on the reported workstation for the preceding release).
- Administrator privileges for update/removal only; System Protection enabled for applying the update.

New Outlook, 32-bit Outlook and other platform combinations have not been validated.

## Build from source

Use a fresh checkout and open non-elevated Windows PowerShell in the project directory:

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
.\build-xls.ps1 -ComputerName $env:COMPUTERNAME -ConfirmBuildOnly
```

The build uses the legacy NuGet resolver, isolated Worker package cache, compile/runtime asset checks and NuGet security audit. It runs lifecycle and Worker selftests, including the synthetic XLS fixture, and produces `artifacts\x64\build-manifest.json` with SHA256 hashes. Stop on failure. No COM registration occurs during build. Older build scripts are retained for historical reference only; use `build-xls.ps1` for 1.0.1.

If a verified prebuilt update ZIP is attached to the release, extract it into a fresh folder and skip the build step. It must contain the scripts, test fixtures and complete `artifacts\x64` directory.

## Update from 1.0.0-RC1

Confirm the baseline and other Outlook previews are working. Close Outlook and the File Explorer Preview Pane. Open elevated Windows PowerShell in the extracted project directory:

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
.\update-xls.ps1 -Mode Preflight -ComputerName $env:COMPUTERNAME
```

Continue only if `XLS UPDATE PREFLIGHT PASSED. No writes.` appears. Preflight verifies the original install journal, runtime hashes, new manifest, registration and exclusive file access. Create a manual restore point with `SystemPropertiesProtection.exe` named exactly `ZipRar Before XLS Update` (valid for two hours).

```powershell
$rp = Get-ComputerRestorePoint |
    Where-Object Description -eq 'ZipRar Before XLS Update' |
    Sort-Object SequenceNumber -Descending | Select-Object -First 1
if (-not $rp) { throw 'Restore point missing.' }
.\update-xls.ps1 -Mode Apply -ComputerName $env:COMPUTERNAME `
    -RestorePoint $rp.SequenceNumber
```

Expected result: `XLS UPDATE COMMITTED.` The updater backs up runtime files, stages replacements outside the runtime directory, verifies installed hashes and runs installed Worker selftests. Record the reported `BackupPath`. On failure, stop and investigate; do not manually replace binaries or start Outlook if rollback is incomplete.

Default install location: `C:\Program Files\ZipRar Previewer for Outlook`.

## Usage

Select a ZIP/RAR attachment in Outlook Classic, enter its password if requested, then select an entry. Use Previous/Next for worksheets and scroll for PDF/DOC pages. Click the page viewer first if scrolling lacks focus. There is no separate direct XLS attachment registration: native Office preview continues to handle those attachments.

## Rollback and removal

To restore 1.0.0-RC1, close Outlook and Explorer Preview Pane, open elevated PowerShell in the update project directory and use the exact backup path reported by Apply:

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
.\update-xls.ps1 -Mode Undo -ComputerName $env:COMPUTERNAME `
    -BackupPath 'actual backup path'
```

The script restores the original runtime and checks registration without writing Registry. This release's Undo path has not been manually regression-tested on the reported workstation. Keep the installation and backup journals outside Git.

For full removal, prefer restoring the baseline first, then use the original RC1 `deploy.ps1` with `-Mode UndoPreflight`, followed by `-Mode Undo` only if preflight succeeds. This unregisters the owned handler, retains files/backups and requires another runtime check. Do not run `deploy.ps1 -Mode Install` against a 1.0.1 build. Do not force-stop shared `prevhost.exe`, manually remove shared registry keys or overwrite runtime files.

For diagnostics run `collect-logs.cmd`; review and redact sensitive paths before sharing.

## Limitations

- XLS uses a basic value grid; full fonts, colors, merged cells, charts and workbook-level password protection are not implemented. Common number/percentage/date formats are supported. Limits: 32 MiB entry, 100 sheets, 200 rows, 60 columns, 5,000 nonempty cells per sheet and bounded response/timeout.
- XLSX formatting is basic; formulas are not recalculated.
- DOC rendering is approximate, with up to 60,000 characters and 60 pages in layout mode. Complex styles, tables, images, headers and footers may not be reproduced. DOCX is text-only.
- Some password-protected PDFs or unsupported archive variants may fail. No editing, export or save/extract feature.

## Validation status

Manual user-reported regression, December 2026:

| Check | Result |
| --- | --- |
| XLS Unicode / Vietnamese | PASS |
| XLS numbers, percentages and dates | PASS |
| XLS worksheet navigation | PASS |
| XLS in password-protected archive | PASS |
| XLSX unchanged | PASS |
| DOC and DOCX | PASS |
| Continuous PDF preview | PASS |
| DWG thumbnail | PASS |
| Independent DWG Previewer | PASS |
| Foxit PDF Previewer | PASS |
| Direct Word/Excel preview and other add-ins | PASS |
| 20 transitions XLS inside archive ↔ direct DWG | PASS |
| Windows restart | PASS |

**13/13 reported checks passed.** Long-term use, independent clean installation, rollback and removal of 1.0.1 remain unverified. See [XLS-TEST.md](XLS-TEST.md) and [CHANGELOG.md](CHANGELOG.md).

## Repository structure

```text
ZipRar.Previewer/           # COM handler and UI
ZipRar.Previewer.Worker/    # Isolated archive worker and renderers
tests/                     # Synthetic fixtures and lifecycle smoke test
build-xls.ps1               # Current build entry point
update-xls.ps1              # Baseline-verified update and rollback
Registry-Release.ps1       # Registration safety helpers
deploy.ps1                  # Historical 1.0.0 installer / unregistration
collect-logs.cmd            # Diagnostic launcher
CHANGELOG.md                # Release history
XLS-TEST.md                 # XLS regression record
```

## Dependencies and licensing

The Worker uses [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader) 3.9.0 (MIT), [SharpCompress](https://github.com/adamhathcock/sharpcompress) 0.50.12, [PDFium Win32](https://www.nuget.org/packages/bblanchon.PDFium.Win32/160.0.8193) 160.0.8193 and supporting .NET packages declared in the project file. Their respective licenses apply. No project-level open-source license has been selected. Review applicable redistribution notices and licenses before making the repository public or distributing binaries; preserve required third-party notices.

Keep the previously tested release and local recovery data. See [CHANGELOG.md](CHANGELOG.md) for release history.
