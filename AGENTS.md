# KeyPulse: rules for AI agents

1. Do not run `.\build.cmd` (public official release) unless the user explicitly asks for it. Use `.\dev_build.cmd` for a local build only.
2. Read `.\docs\index.md` before changing any file, then open only the architecture file(s) it routes you to.
3. Update the matching documentation in the same change, so no doc is ever out of date or misleading.
4. Before calling a task finished: add a technical entry to `docs/changes.md` and a plain-English bullet to `docs/CHANGELOG.md`, both under `## [Unreleased]`; then run `dotnet test tests/KeyPulse.Tests` (or `.\dev_build.cmd`) and confirm it passes.
5. Private files belong in `..\Projects_Sensitive_Data\KeyPulse\`, never in the repository. Signing keys stay in the Windows certificate store.
