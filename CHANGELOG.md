# Changelog

## [1.0.1-RC1] — 2026-12-08

### Added
- Legacy Excel `.xls` preview for binary workbooks inside ZIP/RAR archives.
- ExcelDataReader 3.9.0 in the isolated Worker.
- Basic worksheet navigation, Unicode text, cached values and common number, percentage and date formatting.
- Synthetic `legacy.xls` fixture and XLS selftests.
- `build-xls.ps1` and `update-xls.ps1` for audited builds and a hash-verified update from 1.0.0-RC1, with runtime backups and rollback support.

### Changed
- DLL and Worker file versions to 1.0.1.0; assembly version remains 1.0.0.0.
- Diagnostic logging identifies the new release.
- README and regression documentation reflect the reported production results.

### Unchanged
- COM identity, installation location and ZIP/RAR registrations.
- XLSX, DOC/DOCX, PDF and DWG rendering logic.
- Dedicated STA lifecycle and external preview-handler isolation approach.

### Validation
- 13/13 manual production regression checks reported PASS, including 20 XLS-to-direct-DWG transitions and Windows restart.
- Rollback, clean-machine installation/removal and long-term reliability remain unverified.
- This is an update package, not a standalone clean installer. Retain 1.0.0-RC1 and original recovery journals.

## [1.0.0-RC1] — December 2026

### Added
- Initial release of ZIP/RAR Previewer for Outlook under the new product identity.
- Archive browsing, password support, PDF, DWG embedded thumbnails, XLSX, formatted DOC, DOCX text, images and plain text.
- Isolated Worker, cancellation, COM ownership checks, controlled installation/unregistration and diagnostic logging.
- Revised build script using the legacy NuGet resolver and isolated Worker cache.

### Validation
- 13/13 manual production regression checks reported PASS on one Windows 11 / Outlook Classic x64 workstation.
- Extended stability, clean-machine removal and interrupted-install recovery were not validated.

[1.0.1-RC1]: ../../releases/tag/v1.0.1-rc1
[1.0.0-RC1]: ../../releases/tag/v1.0.0-rc1
