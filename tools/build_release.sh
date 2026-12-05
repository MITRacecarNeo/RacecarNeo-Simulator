#!/usr/bin/env bash
# Builds the RacecarSim release players with the autograder key embedded.
#
# Usage: tools/build_release.sh [--unity PATH] [--output DIR] [--platforms Windows,Mac,Linux]
#
#   --unity PATH    Unity editor executable (or set UNITY). Default: the Unity Hub location of
#                   the version in RacecarSim/ProjectSettings/ProjectVersion.txt.
#   --output DIR    Output folder (default: RacecarSim/Builds/release). The players go to
#                   DIR/v<version>/; logs go to DIR/logs/.
#   --platforms P   Comma-separated subset of Windows,Mac,Linux (default: all three).
#
# Before building it checks that RacecarSim/secrets/autograder-key.txt holds a 32-hex-character
# key (never printed or copied anywhere), that the key file is ignored by git, that the working
# tree is clean, and that the Unity build modules are installed. It then runs the score-code
# self-check (EditMode test ReleaseSelfCheckTests), builds with PlayerBuilds.BuildAllBatch, and
# checks build.json. Works in Git Bash on Windows and in bash on macOS and Linux.

set -euo pipefail

die() {
    echo "ERROR: $*" >&2
    exit 1
}

usage() {
    sed -n '2,17p' "$0" | sed 's/^# \{0,1\}//'
}

# Windows paths for Unity when running in Git Bash; unchanged elsewhere
native_path() {
    if command -v cygpath >/dev/null 2>&1; then
        cygpath -w "$1"
    else
        printf '%s\n' "$1"
    fi
}

lowercase() {
    printf '%s' "$1" | tr '[:upper:]' '[:lower:]'
}

UNITY_EXE=${UNITY:-}
OUTPUT=""
PLATFORMS="Windows,Mac,Linux"
while [ $# -gt 0 ]; do
    case "$1" in
        --unity) [ $# -ge 2 ] || die "--unity needs a path"; UNITY_EXE=$2; shift 2 ;;
        --output) [ $# -ge 2 ] || die "--output needs a folder"; OUTPUT=$2; shift 2 ;;
        --platforms) [ $# -ge 2 ] || die "--platforms needs a list"; PLATFORMS=$2; shift 2 ;;
        -h|--help) usage; exit 0 ;;
        *) die "unknown option '$1' (see --help)" ;;
    esac
done

ROOT=$(cd "$(dirname "$0")/.." && pwd)
PROJECT="$ROOT/RacecarSim"
KEY_FILE="$PROJECT/secrets/autograder-key.txt"
[ -f "$PROJECT/ProjectSettings/ProjectVersion.txt" ] || die "no Unity project at $PROJECT"

# 1. Autograder key
[ -f "$KEY_FILE" ] || die "no autograder key at RacecarSim/secrets/autograder-key.txt. Put the 32-hex-character key there (it is gitignored) and run again."
KEY_HEX=$(tr -d ' \t\r\n' < "$KEY_FILE")
printf '%s' "$KEY_HEX" | grep -Eq '^[0-9A-Fa-f]{32}$' \
    || die "RacecarSim/secrets/autograder-key.txt must hold exactly 32 hex characters (16 bytes); it holds ${#KEY_HEX} characters or non-hex text."
unset KEY_HEX
git -C "$ROOT" check-ignore -q "$KEY_FILE" || die "RacecarSim/secrets/autograder-key.txt is not ignored by git; refusing to build."

# 2. Clean working tree, so build.json records an exact commit
[ -z "$(git -C "$ROOT" status --porcelain)" ] \
    || die "the working tree has uncommitted changes (git status); commit or stash them first."
COMMIT=$(git -C "$ROOT" rev-parse HEAD)

# 3. Unity editor and build modules
UNITY_VERSION=$(sed -n 's/^m_EditorVersion: *//p' "$PROJECT/ProjectSettings/ProjectVersion.txt" | tr -d '\r')
if [ -z "$UNITY_EXE" ]; then
    for candidate in \
        "/c/Program Files/Unity/Hub/Editor/$UNITY_VERSION/Editor/Unity.exe" \
        "/Applications/Unity/Hub/Editor/$UNITY_VERSION/Unity.app/Contents/MacOS/Unity" \
        "$HOME/Unity/Hub/Editor/$UNITY_VERSION/Editor/Unity"; do
        if [ -x "$candidate" ]; then
            UNITY_EXE=$candidate
            break
        fi
    done
fi
[ -n "$UNITY_EXE" ] || die "Unity $UNITY_VERSION not found; pass --unity PATH or set UNITY."
[ -x "$UNITY_EXE" ] || die "Unity editor not found or not executable: $UNITY_EXE"

# Build modules are folders named <Platform>StandaloneSupport under PlaybackEngines (the
# Windows/Linux editor keeps them in Editor/Data, the macOS editor inside and next to Unity.app).
UNITY_DIR=$(dirname "$UNITY_EXE")
MODULES=""
for engines in "$UNITY_DIR/Data/PlaybackEngines" "$UNITY_DIR/../PlaybackEngines" "$UNITY_DIR/../../../PlaybackEngines"; do
    if [ -d "$engines" ]; then
        MODULES="$MODULES $(lowercase "$(ls "$engines")" | tr '\n' ' ')"
    fi
done

PLATFORM_LIST=$(printf '%s' "$PLATFORMS" | tr ',' ' ')
MISSING=""
for platform in $PLATFORM_LIST; do
    case "$platform" in
        Windows) module=windowsstandalonesupport; label="Windows Build Support (Mono)" ;;
        Mac) module=macstandalonesupport; label="Mac Build Support (Mono)" ;;
        Linux) module=linuxstandalonesupport; label="Linux Build Support (Mono)" ;;
        *) die "unknown platform '$platform' (use Windows, Mac, Linux)" ;;
    esac
    case " $MODULES " in
        *" $module "*) ;;
        *) MISSING="$MISSING
  - $platform: install \"$label\" for Unity $UNITY_VERSION (Unity Hub > Installs > Add modules)" ;;
    esac
done
[ -z "$MISSING" ] || die "missing Unity build modules:$MISSING
Install them, or build fewer platforms with --platforms (the release is then incomplete)."

VERSION=$(sed -n 's/^ *bundleVersion: *//p' "$PROJECT/ProjectSettings/ProjectSettings.asset" | tr -d '\r')
[ -n "$VERSION" ] || die "could not read bundleVersion from ProjectSettings.asset"
OUTPUT=${OUTPUT:-$PROJECT/Builds/release}
mkdir -p "$OUTPUT/logs"
OUTPUT=$(cd "$OUTPUT" && pwd)
PUBLISH="$OUTPUT/v$VERSION"

echo "RacecarSim release build"
echo "  version   $VERSION (commit ${COMMIT:0:12})"
echo "  unity     $UNITY_EXE"
echo "  platforms $PLATFORM_LIST"
echo "  output    $PUBLISH"

# 4. Score-code self-check with the configured key
echo "Running the score-code self-check..."
SELF_CHECK="$OUTPUT/logs/self-check.xml"
rm -f "$SELF_CHECK"
"$UNITY_EXE" -batchmode -nographics -projectPath "$(native_path "$PROJECT")" \
    -logFile "$(native_path "$OUTPUT/logs/self-check.log")" \
    -runTests -testPlatform EditMode -testFilter ReleaseSelfCheckTests \
    -testResults "$(native_path "$SELF_CHECK")" || true
[ -f "$SELF_CHECK" ] || die "the self-check did not run; see $OUTPUT/logs/self-check.log"
grep -Eq '<test-run [^>]*result="Passed"[^>]* passed="1"' "$SELF_CHECK" \
    || die "the score-code self-check failed or was skipped; see $SELF_CHECK"
echo "  self-check passed: a score code encrypted with the key decrypts back to its payload."

# 5. Build the players
echo "Building players (this takes a while)..."
rm -rf "$PUBLISH"
BUILD_STATUS=0
"$UNITY_EXE" -batchmode -nographics -quit -projectPath "$(native_path "$PROJECT")" \
    -logFile "$(native_path "$OUTPUT/logs/build.log")" \
    -executeMethod PlayerBuilds.BuildAllBatch \
    -racecarsim-build-output "$(native_path "$OUTPUT")" \
    -racecarsim-build-platforms "$PLATFORMS" || BUILD_STATUS=$?
grep -a 'Player build \[' "$OUTPUT/logs/build.log" | sed 's/^/  /' || true
[ "$BUILD_STATUS" -eq 0 ] || die "Unity exited with $BUILD_STATUS; see $OUTPUT/logs/build.log"

# 6. Check build.json
MANIFEST="$PUBLISH/build.json"
[ -f "$MANIFEST" ] || die "no build.json at $MANIFEST"
grep -Eq '"keyEmbedded": *true' "$MANIFEST" || die "build.json: keyEmbedded is not true"
grep -Eq '"treeClean": *true' "$MANIFEST" || die "build.json: treeClean is not true"
grep -q "\"commit\": *\"$COMMIT\"" "$MANIFEST" || die "build.json: commit is not $COMMIT"
for platform in $PLATFORM_LIST; do
    case "$platform" in
        Windows) executable=RacecarSim.exe ;;
        Mac) executable=RacecarSim.app ;;
        Linux) executable=RacecarSim.x86_64 ;;
    esac
    grep -q "\"$platform: Succeeded\"" "$MANIFEST" || die "build.json: $platform did not succeed"
    [ -e "$PUBLISH/$platform/$executable" ] || die "missing $platform/$executable"
done
[ ! -e "$PROJECT/Assets/Scripts/Static/AutograderKey.Generated.cs" ] || die "the generated key source was not removed"
# Unity writes Burst debug symbols next to the players; they are not part of the release
for platform in $PLATFORM_LIST; do
    rm -rf "$PUBLISH/$platform"/*_BurstDebugInformation_DoNotShip
done
[ -z "$(git -C "$ROOT" status --porcelain)" ] || die "the build changed tracked files (git status)"

echo
echo "Release build OK"
echo "  version $VERSION, commit ${COMMIT:0:12}, keyEmbedded true, treeClean true"
for platform in $PLATFORM_LIST; do
    echo "  $platform: Succeeded"
done
for platform in Windows Mac Linux; do
    case " $PLATFORM_LIST " in
        *" $platform "*) ;;
        *) echo "  NOTE: $platform was not built (--platforms $PLATFORMS); this release is incomplete." ;;
    esac
done
echo "Publish this folder: $PUBLISH"
