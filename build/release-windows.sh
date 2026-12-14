#!/usr/bin/env bash
# Builds the Windows installer (Setup.exe) and update packages with Velopack, optionally publishing
# them as a GitHub release that installed copies of the app update from.
#
# Usage: build/release-windows.sh <version> [--upload]
#   <version>   SemVer, e.g. 0.2.0 (must be higher than the last release for updates to apply)
#   --upload    Create a GitHub release and upload the packages (needs `gh auth login` or GITHUB_TOKEN)
#
# Env:
#   WLED_REPO_URL  GitHub repo that hosts releases (default https://github.com/vic10us/wled-native)
#   RID            Runtime, default win-x64 (win-arm64 also works)
set -euo pipefail

VERSION="${1:?usage: $0 <version> [--upload]}"
UPLOAD="${2:-}"
REPO_URL="${WLED_REPO_URL:-https://github.com/vic10us/wled-native}"
RID="${RID:-win-x64}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PUBLISH_DIR="$ROOT/artifacts/publish/$RID"
RELEASES_DIR="$ROOT/artifacts/releases/$RID"
TOKEN="${GITHUB_TOKEN:-$(gh auth token 2>/dev/null || true)}"

cd "$ROOT"
dotnet tool restore >/dev/null

echo "==> Publishing $VERSION for $RID"
rm -rf "$PUBLISH_DIR"
dotnet publish src/WledNative.App -c Release -r "$RID" --self-contained \
  -p:Version="$VERSION" -p:UpdateUrl="$REPO_URL" -o "$PUBLISH_DIR"

mkdir -p "$RELEASES_DIR"
echo "==> Fetching previous release (for delta updates)"
dotnet vpk "[win]" download github --repoUrl "$REPO_URL" ${TOKEN:+--token "$TOKEN"} \
  -o "$RELEASES_DIR" --channel "$RID" || echo "    (no previous release found; full package only)"

echo "==> Packing"
dotnet vpk "[win]" pack \
  --packId WledNative --packVersion "$VERSION" --packDir "$PUBLISH_DIR" \
  --mainExe WledNative.exe --packTitle "WLED Native" --packAuthors "WLED Native" \
  --icon src/WledNative.App/Assets/wled.ico --channel "$RID" \
  --outputDir "$RELEASES_DIR"

if [[ "$UPLOAD" == "--upload" ]]; then
  echo "==> Uploading GitHub release v$VERSION"
  dotnet vpk "[win]" upload github --repoUrl "$REPO_URL" --token "$TOKEN" \
    -o "$RELEASES_DIR" --channel "$RID" --publish --releaseName "WLED Native $VERSION" --tag "v$VERSION" --merge
fi

echo
echo "Installer: $RELEASES_DIR/WledNative-$RID-Setup.exe"
ls -la "$RELEASES_DIR"
