# NingLauncher 3.9.0 — requirements and handoff

Baseline: isolated NingLauncher 3.8.0. Other tasks, processes and launcher data
were not modified. Release documentation: `docs/IMPORT-SHORTCUTS-3.9.0.md`.

## Implementation / checks

- [x] First normal entry: bounded discovery of common launcher directories.
- [x] Unchecked instance selection, data-category selection, skip, rescan, manual folder.
- [x] Separate size/file preview before copy; durable completion flag, manual reopening.
- [x] Copy-only allowlist; exclude accounts, tokens, foreign runtimes/JVM/launch hooks.
- [x] Exact Minecraft/Fabric/NeoForge metadata; unsupported/ambiguous loaders explained.
- [x] Source/own-home overlap and link protection; staged copy, cancellation, rollback.
- [x] New stable IDs, duplicate-source protection, manifest/config persistence.
- [x] Deferred exact imported runtime preparation in ordinary and direct play routes.
- [x] Windows desktop shortcut implementation: stable ID, explicit home, native quoting,
      unique filenames and COM cleanup. Compiled; actual Windows execution pending.
- [x] CLI parsed before Paths initialization; direct branch never constructs MainWindow.
- [x] Direct orchestration preserves authentication, Java, files, mods, backups and logs.
- [x] Clear interactive-reauthentication errors; no development auth bypass in direct path.
- [x] One writer per data directory; hidden bootstrap held until game exit.
- [x] 306 deterministic regression cases passed across nine console suites.
- [x] All seven `tests/check_*.py` static scripts passed (includes 17 new wiring checks).
- [x] Final Release/win-x64/self-contained cross-build exited 0 with SDK 8.0.428.
      Existing ContentBrowserView CS1998 warning remains; analyzers disabled for
      resource-constrained compilation, not represented as a clean analyzer audit.
- [x] Standard SDK self-contained Publish completed with exit code 0.
- [x] Windows shortcut regression compiles and reports SKIP on Linux ARM64.
- [ ] Interactive WPF/Windows COM checks, real accounts and actual Minecraft launch.
      These cannot be inferred from cross-compilation or dependency fakes.

## Delivery / continuation

Runtime ZIPs contain the exact standard SDK Publish output, including the newly
compiled EXE, application DLL, Core DLL and publish-resolved dependency metadata.
To save disk space, internal publish staging uses symbolic links to existing build
outputs and SDK/NuGet files; ZIP entries contain real bytes, not links. The prior
3.8.0 publish is only read to compare dependency compatibility. Packaging checks dependency
compatibility, x64/version metadata, ZIP CRC/hash equality, source equality, and
patch application to the clean isolated baseline. See the accompanying release
report for the final artifact-verification result and file checksums.

Do not start a resource-intensive game test in parallel with build or packaging.
The host is Linux ARM64 with a shared 3 GiB cgroup limit; no Windows/Wine runtime
is available. Final build and tests are completed before packaging.

Next step on a Windows machine: run `ShortcutWindowsRegression`, then the manual
acceptance checklist in the feature document against a disposable data profile.
Pay particular attention to DPI/layout, real source formats, cancellation/disk-full,
expired login, missing Java/game files, windowless startup and lease release.
