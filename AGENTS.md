# KeyPulse: rules for AI agents

## This project

- **Read first:** `docs/index.md`, then only the files it sends you to.
- **Changelog:** users: `docs/CHANGELOG.md`. Developers: `docs/changes.md`. Both under `## [Unreleased]`.
- **Test:** `.\developer_tools\Run_Tests.cmd`
- **Private data:** `..\Projects_Sensitive_Data\KeyPulse\`
- Signing keys stay in the Windows certificate store.

<!-- shared:start (same text in every project; edit it only in Sanitization/docs/agents/AGENTS.shared.md) -->
## Every task, in this order

1. **Look.** Run `git status`. Run `.\developer_tools\Run_Tests.cmd status`: a `NOT RUN` list = tests an earlier session could not run; run them in step 6 with `left`, even if you change no code. Files already changed are not yours. Leave them alone. Except `developer_tools/test-window.json` (the test window's saved size, place and sound; it changes when the user moves the window): commit it with your work, never revert it. Builds and release checks ignore it.
2. **Read.** The "Read first" doc above, then only the docs your task needs. Search long files, do not read them whole.
3. **Change the code.** Write no comments in it.
4. **Docs and changelog.** Fix every doc your change made wrong. Then add your lines under `## Unreleased` in `docs/CHANGELOG.md` (format below).
5. **Clean comments and spacing.** First look, change nothing: `.\developer_tools\Find_and_Remove_Comments.cmd preview --ai`. Read every line it would remove. One of them matters (a false alarm)? Do not apply: tell the user which line and why. All fine? Apply: `"y" | .\developer_tools\Find_and_Remove_Comments.cmd`. Lines have moved: read a file again before you edit it again.
6. **Test. Always, after every code change.** Only with `.\developer_tools\Run_Tests.cmd`, never `dotnet test`, `pytest`, `npm test` or a test file directly: it runs every check of the project behind a small overlay on the user's second screen. New feature or bug fix = add a test for it. A test fails? Fix the cause, then repeat steps 4 to 6. Never skip, delete or weaken a test. What the exit code means:
   - `0` passed. `1` failed: the FAILED lines say which test and why.
   - `5` **the tests are paused by the user** (they are probably playing a game) **or still running** after 8 minutes: the `PAUSED` or `WAITING` line says which. Start no other test or build. Work on what needs no tests, then run `.\developer_tools\Run_Tests.cmd wait`.
   - `4` **the user pressed Stop.** Run no tests and no builds for the rest of the session unless the user says so. Finish the work without them. In your final message, list "Tests NOT run yet" as pending, by project. When the user says "run the tests": `.\developer_tools\Run_Tests.cmd allow`, then `.\developer_tools\Run_Tests.cmd`.
   - `6` **what ran passed, but tests that open windows were NOT run: the user is playing a game.** The `NOT RUN` list names them and why. They are not passed, so the task is not finished:
     1. Finish everything else and commit, but do not push.
     2. Run `.\developer_tools\Run_Tests.cmd left`. It waits until the game is closed, then runs only those tests. You can run commands in the background? Add `--forever` and go on when it ends. You cannot? Run it once, not in a loop.
     3. `0`: push. Still `6`: end your message with "Tests NOT run yet", the project, the test names and "you were playing a game". When the user says "run the tests", do step 2 again.
   - A `FOCUS` line = that test took the keyboard from the user. Give it the test category `OpensWindow` and list it under `"windows"` of its check in `build/app.json` (example: Epic-Games_Account_Switcher). Do the same for every new test that opens a real window, browser or app, or touches the user's clipboard program.
7. **Leak check.** Run `.\developer_tools\Sanitize_Check.cmd`. Real leak = remove it. False alarm = leave the code alone and add a line to `build/sanitize-allowlist.txt`. Already committed, or not sure = ask the user.
8. **Commit and push to `main`.** No need to ask when steps 4 to 7 are clean. Only your own files. Pull request only if `main` is protected. GitHub has commits you do not have and they do not merge cleanly? Stop and tell the user.
9. **Check GitHub after every push.** Run `.\developer_tools\Run_Tests.cmd github`: it waits for the GitHub checks of your commit. You can run commands in the background? Add `--forever` and go on when it ends. What the exit code means:
   - `0` green: finished.
   - `1` red: the task is not finished. The `FAILED` lines say what broke. Fix the cause, then do steps 4 to 9 again. The test passes on the PC and fails only on GitHub? Make the test reliable; do not just start it again. Red for a reason you did not cause and cannot fix? Tell the user.
   - `5` still running: run it once more later. Still `5`? End your message with "GitHub checks still running" and the project.

Only docs changed? Skip steps 5 and 6. GitHub then runs only the leak check, not the tests.

## Changelog: `docs/CHANGELOG.md`

People who use the app read `### What's new for you` in the release and in the app's update window. Write it for them:

```
## Unreleased

### What's new for you
- The window now remembers its size and place.
- Fixed: the app no longer freezes when the network drops.

### Technical
- MainWindow saves Bounds to settings.json; NetworkWatcher cancels pending requests on disconnect.
```

- One change = one line. No line breaks inside a line.
- Plain words a person who does not code understands. Say what they notice, not how it works. No file names, class names or jargon.
- Start with what they get. A fix starts with "Fixed:".
- Developer details go only under `### Technical`, also one line each.
- Never write a version or date heading: the release adds it.

## Private data

- Keys, passwords, real names, e-mails, servers and real settings are never inside this project folder.
- If the project must have them, they are in the "Private data" folder above, outside the project. Its `README.md` says what each file is for.
- Something private is missing? Look there first. Do not search the PC and do not make it up.
- The folder does not exist yet and you need it? Create it with the exact name of the project folder, and add a `README.md`.
- Docs here say where a private file is and what it is for. Never what is inside it.

## Ask the user first

Public release (`.\build.cmd`; use `.\dev_build.cmd` for a local build; a release keeps the newest 10 releases and deletes older ones with their tags), deleting files, undoing work or rewriting history in git, force push, `ai-sanitize fix --all`.

## Never

Skip a hook or a check (`--no-verify`). Use anything that costs money. Say "done" when a test failed or was not run.
<!-- shared:end -->
