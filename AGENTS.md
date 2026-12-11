# KeyPulse: rules for AI agents

## This project

- **Read first:** `docs/index.md`, then only the files it sends you to.
- **Changelog:** users: `docs/CHANGELOG.md`. Developers: `docs/changes.md`. Both under `## [Unreleased]`.
- **Test:** `dotnet test tests/KeyPulse.Tests`
- **Private data:** `..\Projects_Sensitive_Data\KeyPulse\`
- Signing keys stay in the Windows certificate store.

<!-- shared:start (same text in every project; edit it only in Sanitization/docs/agents/AGENTS.shared.md) -->
## Every task, in this order

1. **Look.** Run `git status`. Files already changed are not yours. Leave them alone.
2. **Read.** The "Read first" doc above, then only the docs your task needs. Search long files, do not read them whole.
3. **Change the code.** Write no comments in it.
4. **Docs.** Fix every doc your change made wrong. Add to the top of the changelog: one simple line for users (they see it as "what is new" in the release and the update window) and one technical line for developers.
5. **Remove comments.** Run `.\developer_tools\Find_and_Remove_Comments.cmd` and read the list. Then run `"y" | .\developer_tools\Find_and_Remove_Comments.cmd`. Lines have moved: read a file again before you edit it again.
6. **Test. Always, after every code change.** New feature or bug fix = add a test for it. A test fails? Fix the cause, then repeat steps 4 to 6. Never skip, delete or weaken a test.
7. **Leak check.** Run `.\developer_tools\Sanitize_Check.cmd`. Real leak = remove it. False alarm = leave the code alone and add a line to `build/sanitize-allowlist.txt`. Already committed, or not sure = ask the user.
8. **Commit and push to `main`.** No need to ask when steps 4 to 7 are clean. Only your own files. Pull request only if `main` is protected. GitHub has commits you do not have and they do not merge cleanly? Stop and tell the user.

Only docs changed? Skip steps 5 and 6.

## Private data

- Keys, passwords, real names, e-mails, servers and real settings are never inside this project folder.
- If the project must have them, they are in the "Private data" folder above, outside the project. Its `README.md` says what each file is for.
- Something private is missing? Look there first. Do not search the PC and do not make it up.
- The folder does not exist yet and you need it? Create it with the exact name of the project folder, and add a `README.md`.
- Docs here say where a private file is and what it is for. Never what is inside it.

## Ask the user first

Public release (`.\build.cmd`; use `.\dev_build.cmd` for a local build), deleting files, undoing work or rewriting history in git, force push, `ai-sanitize fix --all`.

## Never

Skip a hook or a check (`--no-verify`). Use anything that costs money. Say "done" when a test failed or was not run.
<!-- shared:end -->
