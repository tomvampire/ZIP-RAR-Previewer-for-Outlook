# 1.0.1-RC1 — Manual production regression record

User-reported results, December 2026, on the production Windows 11 / Outlook Classic x64 workstation.

- [x] XLS Vietnamese / Unicode
- [x] XLS numbers, percentages and dates
- [x] XLS worksheet navigation
- [x] XLS inside password-protected ZIP/RAR
- [x] XLSX preview unchanged
- [x] DOC and DOCX
- [x] Continuous PDF pages
- [x] DWG thumbnail inside archive
- [x] Independent DWG Previewer
- [x] Foxit PDF Previewer
- [x] Direct Word/Excel and other add-ins
- [x] Switch XLS inside archive to direct DWG 20 times
- [x] Windows restart

Result: **13/13 PASS** (reported by the user; not an independent test run).

Additional acceptance checks not confirmed for this release:

- [ ] Rollback to 1.0.0-RC1 on a spare system
- [ ] Full unregistration/removal and clean-machine installation sequence
- [ ] Extended use and interrupted-update recovery

Fixture: `tests/legacy.xls`, also in `tests/feature-test.zip`. Check Vietnamese text, 1250, 25.00% and the second sheet.
