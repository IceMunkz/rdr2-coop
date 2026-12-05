#!/bin/bash
# Packages a community test build (docs/TRACKS.md: any track) from the previous release's folder:
#   tools/community-install/package-test.sh VERSION PREVIOUS_RELEASE_DIR NEW_RELEASE_DIR
# e.g. tools/community-install/package-test.sh 0.9.1-beta.6-community.1-test1 ../release/community.5-test10-release ../release/community.1-test1-release
# Builds the mod (net9.0), the setup and the single-file installer; copies the previous package and swaps in the new
# RDR2Coop.dll, RDR2Coop.ini, README.txt, RDR2-Coop-Setup.exe and VERSION.txt; rewrites both SHA256SUMS.txt; zips the
# full package and the DLL-only one; checks the installer carries the zip byte for byte; prints the three SHA-256s.
# PRIVACY_PATTERNS=FILE (one string per line, kept outside the repo): every file is checked for them, printing only
# whether any matched, never the strings. Publishing is a separate, manual step (docs/TRACKS.md).
# Git Bash on Windows: needs dotnet, python3 and powershell.exe.
set -euo pipefail
[ $# -eq 3 ] || { sed -n 2,9p "$0"; exit 2; }
V=$1; PREV=$(cd "$2" && pwd); OUT=$3
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
DOTNET="${DOTNET:-/c/Program Files/dotnet/dotnet.exe}"
N=RDR2-Coop-Community-Fixes
cd "$ROOT"

[ "$(tr -d '\r\n' < VERSION)" = "$V" ] || { echo "VERSION says $(tr -d '\r\n' < VERSION), not $V: set and commit it first"; exit 1; }
[ -z "$(git status --porcelain --untracked-files=no)" ] || { echo "uncommitted changes: commit first, so the build matches a tag"; exit 1; }
[ -d "$PREV/$N" ] && [ -d "$PREV/pkg" ] || { echo "$PREV has no $N/ and pkg/ folders"; exit 1; }
[ ! -e "$OUT" ] || { echo "$OUT exists already"; exit 1; }

build() {   # a failed build stops here; a clean one prints its warning and error counts
    local o; o=$("$DOTNET" build "$@" -c Release -nologo -v q 2>&1) || { echo "$o"; echo "build failed: $1"; exit 1; }
    echo "$(basename "$1"): $(echo "$o" | grep -E 'Warning\(s\)|Error\(s\)' | tr -s ' ' | tr '\n' ' ')"
}

echo "== build and test"
build src/RDR2Coop.csproj -f net9.0
build tools/community-install/Setup/RDR2CoopCommunitySetup.csproj
"$DOTNET" run --project tests/NetTests.csproj -c Release | tail -1 | tee /dev/stderr | grep -q " 0 failed"
(cd server && python3 test_relay.py 2>&1 | tail -1 | grep -qx OK) || { echo "server tests failed"; exit 1; }
grep -q "\"$V\"" build/BuildInfo.cs || { echo "build/BuildInfo.cs doesn't say $V"; exit 1; }

echo "== package"
mkdir -p "$OUT"; OUT=$(cd "$OUT" && pwd)
cp -r "$PREV/$N" "$PREV/pkg" "$OUT/"
DLL=src/bin/Release/net9.0/RDR2Coop.dll
cp "$DLL" "$OUT/$N/files/RDR2Coop/RDR2Coop.dll"
cp "$DLL" "$OUT/pkg/RDR2Coop/RDR2Coop.dll"
cp tools/community-install/Setup/bin/Release/net48/RDR2-Coop-Setup.exe "$OUT/$N/RDR2-Coop-Setup.exe"
printf '%s' "$V" > "$OUT/$N/VERSION.txt"
python3 -I - "$ROOT" "$OUT" "$N" "$V" <<'PY'
import hashlib, os, re, sys
root, out, n, v = sys.argv[1:]
def put(src, dst):   # the repo's text, with the line endings the packaged copy had
    s = open(src, 'rb').read().replace(b'\r\n', b'\n'); crlf = b'\r\n' in open(dst, 'rb').read()
    open(dst, 'wb').write(s.replace(b'\n', b'\r\n') if crlf else s)
put(os.path.join(root, 'RDR2Coop.ini'), os.path.join(out, n, 'files', 'scripts', 'RDR2Coop.ini'))
put(os.path.join(root, 'tools', 'community-install', 'README.txt'), os.path.join(out, n, 'README.txt'))
r = os.path.join(out, 'pkg', 'README-COMMUNITY-FIXES.txt')
readme = open(r, 'rb').read()   # read before opening it to write: that empties it
open(r, 'wb').write(re.sub(rb'0\.9\.[0-9]+-beta\.[0-9]+(?:\.[0-9]+)*-community\.[0-9]+(?:-[0-9A-Za-z]+)*', v.encode(), readme))
for d in (os.path.join(out, n), os.path.join(out, 'pkg')):   # SHA256SUMS.txt: 'hash  rel\path', sorted, same line endings
    p = os.path.join(d, 'SHA256SUMS.txt'); old = open(p, 'rb').read() if os.path.exists(p) else b''
    nl = b'\r\n' if b'\r\n' in old else b'\n'; rows = []
    for w, _, names in os.walk(d):
        for f in names:
            full = os.path.join(w, f); rel = os.path.relpath(full, d).replace('/', chr(92))
            if rel != 'SHA256SUMS.txt': rows.append((rel, hashlib.sha256(open(full, 'rb').read()).hexdigest()))
    rows.sort(key=lambda x: x[0].lower())
    open(p, 'wb').write(nl.join(f'{h}  {rel}'.encode() for rel, h in rows) + (nl if old.endswith(nl) or not old else b''))
    print(f'{os.path.basename(d)}: {len(rows)} files')
PY

echo "== zips and installer"
WOUT=$(cygpath -w "$OUT")
powershell.exe -NoProfile -Command "Compress-Archive -Path '$WOUT\\$N' -DestinationPath '$WOUT\\$N-$V.zip'; Compress-Archive -Path '$WOUT\\pkg\\*' -DestinationPath '$WOUT\\$N-$V-DLL-only.zip'"
build tools/community-install/Installer/RDR2CoopInstaller.csproj "-p:Payload=$WOUT\\$N-$V.zip"
cp tools/community-install/Installer/bin/Release/net48/RDR2-Coop-Installer.exe "$OUT/$N-$V-Installer.exe"

echo "== checks"
python3 -I - "$OUT" "$N" "$V" "${PRIVACY_PATTERNS:-}" <<'PY'
import glob, os, sys, zipfile
out, n, v, pats_file = sys.argv[1:]
exe = open(os.path.join(out, f'{n}-{v}-Installer.exe'), 'rb').read()
print('installer carries the zip byte for byte:', open(os.path.join(out, f'{n}-{v}.zip'), 'rb').read() in exe)
print('mod DLL says', v + ':', v.encode('utf-16-le') in open(os.path.join(out, n, 'files', 'RDR2Coop', 'RDR2Coop.dll'), 'rb').read())
if pats_file:
    pats = [l.strip().lower() for l in open(pats_file, encoding='utf-8') if len(l.strip()) >= 3]
    for f in sorted(glob.glob(os.path.join(out, '*.exe')) + glob.glob(os.path.join(out, '*.zip'))):
        blobs = [open(f, 'rb').read()]
        if f.endswith('.zip'):
            with zipfile.ZipFile(f) as z: blobs += [z.read(x) for x in z.namelist()]
        hit = any(p in b.decode(e, 'replace').lower() for b in blobs for e in ('utf-8', 'utf-16-le', 'latin-1') for p in pats)
        print(os.path.basename(f), 'MATCHES a private pattern' if hit else 'clean', f'({len(pats)} patterns)')
else: print('privacy check skipped: set PRIVACY_PATTERNS to a file of strings that must not ship')
PY
(cd "$OUT" && sha256sum "$N-$V-Installer.exe" "$N-$V.zip" "$N-$V-DLL-only.zip" | sed 's/ \*/  /')
echo "== done: write $OUT/RELEASE-NOTES.md, then tag and publish (docs/TRACKS.md)"
