# v1.0.1-rc1 — Legacy XLS Support

## What's new
- Preview Excel 97–2003 `.xls` files inside ZIP and RAR archives.
- Unicode/Vietnamese text, cached values, common numeric formats, percentages and dates.
- Navigate worksheets using the existing preview controls.
- ExcelDataReader runs in the isolated Archive Worker; no Office automation.

## Compatibility
All 13 manual production regression checks were reported PASS on one Windows 11 / Outlook Classic x64 workstation, including 20 XLS-to-DWG preview transitions and a Windows restart. Existing PDF, DWG, XLSX, DOC, DOCX and external preview handlers continued to work in the reported tests.

## Installation
**Update only:** requires an existing verified v1.0.0-rc1 installation and its original journals/backups. Follow README.md. If the prebuilt update ZIP is attached, use it instead of building from source. On a new machine, install and validate v1.0.0-rc1 first, then update. Do not use the historical deploy.ps1 Install mode with this version's build.

## Known limitations
Basic XLS value grid; no full formatting fidelity, merged cells, charts, formula recalculation or workbook-level password UI. Long-term stability, rollback and clean-machine removal are not yet validated.

Release candidate — manual production regression 13/13 passed.
