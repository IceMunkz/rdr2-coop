# What the community build is

**Free roam co-op with mission support.** That is the whole mod; there is no second track.

- Everyone roams the host's world freely and does their own thing: no leash, no story lock, nobody moved or faded
  without asking.
- Missions are joined, not forced: the host's missions are the shared ones, and the official mission party invites
  partners in (on by default, the host can switch it off; a far-away partner can say N).
- Built on BigCheeseThe3st's latest release, the way the official mod plays, plus community fixes.

| | |
|---|---|
| Branch | `freeroam` (cut from `upstream/main` = 0.9.1-beta.6, official releases merged in; now on 0.9.1-beta.9) |
| Version (`VERSION`) | `0.9.1-beta.<official>-community.N-testM` (now `0.9.1-beta.9-community.1-test3`) |
| Release tag | `v0.9.1-beta.<official>-community.N-testM` |
| Protocol | 14, compatible with the official 0.9.1 (new message kinds only, which the official build ignores) |
| Design | `docs/FREEROAM-PLAN.md` (what was ported and what wasn't) |
| Status | test builds (community.1-test1 published; test1 hosted in game against a stand-in partner, only campfires checked; test2 adds crash and sync fixes, test3 the RedM ideas (docs/REDM-COMPARISON.md); both unplayed) |

## Dropped: linear story co-op

On 6 Dec 2026 the user dropped linear co-op for good: 1-4 players locked to the host's story, a 300 m leash, the
host's fast travel, cutscenes and missions dragging everyone along, "always together". It is not a parked option
and is not coming back. Don't build, port or propose any of it.

- `coop-seamless` (releases `v0.9.0-beta.8.8-community.5-testN`, last test10) and `freeworld` (the no-host
  open-world experiment, `community.5-openworld-test1`) stay on our fork as history only. No new work on either.
- **Never** merge either into `freeroam`: they carry the leash, the story lock and the always-together moves.
  Track-neutral fixes from them (crash fixes, sync fixes, UI pieces) may still be hand-ported; `docs/FREEROAM-PLAN.md`
  section 4 lists the candidates and section 5 what must never come over.

## How changes flow

- **Everything goes on `freeroam`**: fixes, features, the installer. Keep it as close to the official mod's
  behaviour as the fix allows, and keep protocol 14 compatible with the official 0.9.1 unless a change truly
  needs a bump (write down why in the CHANGELOG and here).
- **New official releases**: merge `upstream/main` into `freeroam` (`git fetch upstream && git merge upstream/main`),
  resolve, build and test. Expected conflicts: `VERSION` (keep ours), `CHANGELOG.md` (keep both).
- Push only to our fork, with explicit refspecs:
  `git push origin refs/heads/<branch>:refs/heads/<branch>` (and a tag the same way). Never push to, or open PRs
  or issues on, the upstream repo or other forks.

## Before any commit

```sh
"/c/Program Files/dotnet/dotnet.exe" build src/RDR2Coop.csproj -f net9.0 -c Release -nologo -v q   # 0 warnings
"/c/Program Files/dotnet/dotnet.exe" run --project tests/NetTests.csproj -c Release                 # 0 failed
(cd server && python3 test_relay.py)                                                                # OK
```

The code stays C# 7.3 (the .NET 4.8 build, which can't be built on Windows here). Every rule that decides
something lives in `src/Net` with tests; the game-side code in `src/Mod` stays thin. Nothing here can be tested in
the game automatically: say so in the release notes. Use only natives already proven in the mod (no crashes, no
hand-built memory UI calls).

## Making a test build

1. On `freeroam`, set `VERSION` to the new version and commit it ("Community build <version>").
2. Package it from the previous community release folder (the first free-roam build was packaged from
   `community.5-test10-release`: the package layout, runtime and starter save are the same):

   ```sh
   tools/community-install/package-test.sh <version> <previous release folder> <new release folder>
   ```

   It builds the mod, the setup and the installer, copies the previous package, swaps in the new mod DLL, settings
   file, README, setup and version, rewrites both `SHA256SUMS.txt`, zips the full package and the DLL-only package,
   builds the single-file installer around the zip, checks that the installer carries the zip byte for byte, and
   prints the SHA-256 of all three files. With `PRIVACY_PATTERNS=<file>` (one string per line, kept **outside** the
   repo) it also checks every file for those strings and prints only whether any matched. The DLL-only package's
   `README-COMMUNITY-FIXES.txt` comes from the previous release: check its wording fits free roam.
3. Write `RELEASE-NOTES.md` in the release folder (say it's a test build, and which official version it's on).
4. Tag and publish, as a pre-release that is not Latest:

   ```sh
   git tag -a v<version> -m "RDR2 Co-op Community <version> (test build)"
   git push origin refs/heads/freeroam:refs/heads/freeroam refs/tags/v<version>:refs/tags/v<version>
   gh release create v<version> --repo IceMunkz/rdr2-coop --verify-tag --prerelease --latest=false \
     --title "RDR2 Co-op Community <version> (test build, unofficial)" --notes-file RELEASE-NOTES.md \
     <the installer .exe> <the .zip> <the -DLL-only.zip>
   ```

Only the user decides when a build is published, and when a test build becomes the Latest release.
