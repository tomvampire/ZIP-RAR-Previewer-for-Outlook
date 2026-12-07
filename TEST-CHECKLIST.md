# RC1 acceptance (clean test machine first, repeat on main PC)

Record PASS / FAIL / NOT TESTED separately. Stop if any external handler hangs or fails.
- [ ] Prior to install: PDF/Foxit, DWG/Claude, Word/Excel and other Outlook add-ins work.
- [ ] Read-only Inspect and Preflight pass; no stale archive associations.
- [ ] Build selftests and manifest pass, restore point verified, install transaction committed.
- [ ] ZIP and RAR, password, no save/extraction, unsupported files handled.
- [ ] PDF continuous page view, image color, DWG embedded thumbnail, Excel worksheets, DOCX.
- [ ] DOC: Vietnamese text, direct formatting, approximate pages, scrolling; fallback on unsupported layout.
- [ ] Direct PDF, direct DWG, native Office preview and other add-ins still work.
- [ ] 20 transitions DOC inside archive <-> direct DWG, including while rendering and scrolling.
- [ ] 20 transitions PDF/Excel inside archive <-> direct DWG; resize Reading Pane.
- [ ] Use Outlook for 30 minutes, collect logs; no hangs or accumulating resource problems.
- [ ] Restart Windows and repeat direct PDF/DWG/Office plus ZIP/RAR.
- [ ] UndoPreflight and Undo; no foreign preview registrations altered. Restart and re-test foreign handlers.
- [ ] Keep backup and journal. Reinstall only on verified clean baseline.
