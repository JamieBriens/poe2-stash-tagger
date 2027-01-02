#!/usr/bin/env bash
# Builds the setup file. Without arguments a test build, the next release candidate; with --release the real version.
set -euo pipefail
cd "$(dirname "$0")/.."
version=$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' StashTagger/StashTagger.csproj)
[ -n "$version" ] || { echo "no VersionPrefix in StashTagger.csproj"; exit 1; }
suffix=()
name=$version
if [ "${1:-}" != --release ]; then
  n=1; while [ -e "release/$version-rc.$n" ]; do n=$((n + 1)); done
  name=$version-rc.$n
  suffix=(-p:VersionSuffix=rc.$n)
fi
[ ! -e "release/$name" ] || { echo "release/$name is already there"; exit 1; }
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
dotnet publish StashTagger -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none "${suffix[@]}" -o "$(cygpath -w "$out")" -v q -nologo
mkdir -p "release/$name"
cp "$out/StashTagger.exe" "release/$name/StashTagger-Setup.exe"
echo "release/$name/StashTagger-Setup.exe"
