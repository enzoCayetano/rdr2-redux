# Agent rules

## Worktrees

- Work in its own worktree, not the main checkout: the game loads one `RDR2Coop.dll` built from
  whichever folder deployed last, so two sessions editing and deploying in one checkout overwrite
  each other. Use a `feat/...` or `fix/...` branch off `main`. Skip this for trivial single-file
  edits.
- Only the integration worktree runs `python tools/ingame.py deploy`. Feature worktrees build and
  test, then merge into it.

## Git remotes

- Push only to `origin` (enzoCayetano/rdr2-redux). Always pass `--repo enzoCayetano/rdr2-redux --base main` to `gh pr`. Never open a PR against Erekle2909 or BigCheeseThe3st.
- Finished work goes to `main` by PR and squash merge. The integration worktree pulls `main` before each deploy.

## Wire

- `PlayerState` never gains another trailing field: the parts and events blocks start right after `ActState`, and a new trailing field would be read as a block marker. New data goes in a block.

## Versions

The fork has its own version line, separate from upstream (BigCheeseThe3st, Erekle). Never reuse an
upstream number: the installer keeps any installed build with a higher number
(`tools/WinSetup/RDR2CoopSetup.cs`, `UpdateCheck.Newer`), and upstream tags already exist in this clone.

- `VERSION` is the only place the mod version is set. `build/BuildInfo.cs` is generated from it; never
  edit it.
- Format: `0.<minor>.0-beta.<n>`, with `.<m>` added for a small change on top of `beta.<n>`
  (`0.10.0-beta.8.1`).
- The fork's line starts at `0.10.0-beta.1`.

### Every commit
- A change players can notice gets one line under `## Unreleased` in `CHANGELOG.md`, in the same
  commit. Don't touch `VERSION` yet.
- Credit an upstream merge or port in its line ("from Erekle's 0.9.0-beta.25: ...").

### Every release
One version per release, sized by the biggest change since the previous release. Merges and commits
on their own get no number; they only add lines under `## Unreleased`.

| Biggest change since the last release | Bump | From `0.10.0-beta.18` |
| --- | --- | --- |
| Protocol | minor | `0.11.0-beta.1` |
| New feature | `n`, drop `.<m>` | `0.10.0-beta.19` |
| Fix, tweak, docs, tests, tooling | `m` | `0.10.0-beta.18.1` |

1. Bring `main` up to date and count from the `VERSION` on it.
2. Write the new number to `VERSION`.
3. Rename `## Unreleased` to `## <version> (beta, <date>) - protocol <n>` and add an empty
   `## Unreleased` above it. Newest version stays on top. With nothing for players to notice, the
   entry is one line starting "No game changes:".
4. Update the version text in game: run `python tools/ingame.py deploy` with Story Mode loaded, and
   check that the F10 menu footer shows the new number. It is baked in from `VERSION` at build time,
   so never type a version into the code. If the game isn't running, say the check is still to do.
- If `main` took that number first, redo steps 1 to 4.
- Merge commits and unfinished branches get no number.

### Protocol
- If a change alters what goes over the network (`src/Net/Protocol.cs` message layout or meaning),
  raise `Protocol.Version` and `server/relay.py` `VERSION` together, in the same commit, and note it
  under `## Unreleased`. Ask before doing this: it splits players into groups that can't play together.

### Releasing
When asked to release, cut a release, or tag:
1. Do the steps under Every release: one bump, one entry.
2. Follow `FORK.md` › Releasing for tests, the tag (`v<version>`) and packing.
3. `tools/pack-release.py` takes its notes from that version's entry only, so add the entries since
   the previous release to the draft.

### Leave alone
Old version numbers in `NOTICE`, `FORK.md`, `docs/`, the guides, `CHANGELOG.md` history and test data
are history, not the current version. Don't update them.

## Rebrand
- Player-visible name is RDR2 Redux; files inside the game folder keep the RDR2Coop name (dll, ini, logs, firewall rule) so existing installs keep working.

