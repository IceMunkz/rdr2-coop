# Two tracks, one mod

The community build has two kinds of co-op. Each is developed and tested on its own **track**, so one can ship a
test build without waiting on the other. Both are the same mod: a host picks which kind of game to run (the setup
asks; the co-op menu's Join tab switches it; `FreeWorld=` in `RDR2Coop.ini` holds the choice).

| | Story co-op | Open world |
|---|---|---|
| What it is | 1-4 players locked to the host and playing the host's story: a 300 m leash, and the host's fast travel, cutscenes and missions take everyone along | No host: everyone plays their own save and story in one shared world, and the server owns the record of who runs each NPC, horse and wagon |
| Branch | `coop-seamless` | `freeworld` (story co-op plus open world) |
| Version (`VERSION`) | `0.9.0-beta.8.8-community.5-testN` | `0.9.0-beta.8.8-community.5-openworld-testN` |
| Release tag | `v0.9.0-beta.8.8-community.5-testN` | `v0.9.0-beta.8.8-community.5-openworld-testN` |
| Release folder | `release/community.5-testN-release` | `release/community.5-openworld-testN-release` |
| Design | `src/Mod/MissionParty.cs`, `src/Net/Together.cs`, `src/Net/StoryTravel.cs` | `docs/free-world-design.md` |
| Status | test builds (test8 latest) | test mode, never played in game |

Players see a build by the part from `community.` on (`community.5-test8`, `community.5-openworld-test1`), so they
can tell the tracks apart in the build check.

## How changes flow

- **Shared fixes and story co-op** go on `coop-seamless` first.
- **Open-world work** goes on `freeworld` only.
- After every story release (or any shared fix the open world needs), **merge `coop-seamless` into `freeworld`**:
  `git checkout freeworld && git merge coop-seamless`. Expected conflicts:
  - `VERSION`: keep the open-world one (`git checkout --ours VERSION`);
  - `CHANGELOG.md`: keep both sides' bullets under the Unreleased heading.
  Then build and run every test (below) before committing the merge.
- **Never merge `freeworld` into `coop-seamless`** until open world has been played and the user decides it ships
  in the main build. Until then the story track stays free of open-world code.
- Push only to our fork, with explicit refspecs:
  `git push origin refs/heads/<branch>:refs/heads/<branch>` (and the tag the same way). Never push to, or open PRs
  or issues on, the upstream repo or other forks.

## Before any commit

```sh
"/c/Program Files/dotnet/dotnet.exe" build src/RDR2Coop.csproj -f net9.0 -c Release -nologo -v q   # 0 warnings
"/c/Program Files/dotnet/dotnet.exe" run --project tests/NetTests.csproj -c Release                 # 0 failed
(cd server && python3 test_relay.py)                                                                # OK
```

The code stays C# 7.3 (the .NET 4.8 build). Every rule that decides something lives in `src/Net` with tests; the
game-side code in `src/Mod` stays thin. Nothing here can be tested in the game automatically: say so in the release
notes.

## Making a test build

1. On the track's branch, set `VERSION` to the new version and commit it ("Community build <version>").
2. Package it from the previous release of the same track (or, for the first open-world build, the latest story
   release):

   ```sh
   tools/community-install/package-test.sh <version> <previous release folder> <new release folder>
   ```

   It builds the mod, the setup and the installer, copies the previous package, swaps in the new mod DLL, settings
   file, README, setup and version, rewrites both `SHA256SUMS.txt`, zips the full package and the DLL-only package,
   builds the single-file installer around the zip, checks that the installer carries the zip byte for byte, and
   prints the SHA-256 of all three files. With `PRIVACY_PATTERNS=<file>` (one string per line, kept **outside** the
   repo) it also checks every file for those strings and prints only whether any matched.
3. Write `RELEASE-NOTES.md` in the release folder (copy the last one of the same track; say it's a test build).
4. Tag and publish, as a pre-release that is not Latest:

   ```sh
   git tag -a v<version> -m "RDR2 Co-op Community Fixes <version> (test build)"
   git push origin refs/heads/<branch>:refs/heads/<branch> refs/tags/v<version>:refs/tags/v<version>
   gh release create v<version> --repo IceMunkz/rdr2-coop --verify-tag --prerelease --latest=false \
     --title "RDR2 Co-op Community Fixes <version> (test build, unofficial)" --notes-file RELEASE-NOTES.md \
     <the installer .exe> <the .zip> <the -DLL-only.zip>
   ```

Only the user decides when a build is published, and when a test build becomes the Latest release.
