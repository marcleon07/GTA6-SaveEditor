#!/usr/bin/env bash
# Builds GTA6 SaveEditor for Windows, Linux and macOS into dist/. Needs the .NET 10 SDK.
#   ./build.sh                 every platform
#   ./build.sh linux-x64       only the ones named (win-x64, linux-x64, linux-arm64, osx-x64, osx-arm64)
set -euo pipefail
cd "$(dirname "$0")"
DOTNET=${DOTNET:-dotnet}
command -v "$DOTNET" >/dev/null || DOTNET=~/.dotnet/dotnet
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
VERSION=${VERSION:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' GTA6SaveEditor.csproj)}   # CI passes the tag's version
NUMERIC=${VERSION%%-*}                                                                     # 2.1.0-ci.7 -> 2.1.0 for macOS
RIDS=("$@"); [ ${#RIDS[@]} -eq 0 ] && RIDS=(win-x64 linux-x64 linux-arm64 osx-x64 osx-arm64)
mkdir -p dist

pack() {   # pack <folder in dist> <archive name>: zip when available (keeps the executable bit), else tar.gz
  (cd dist && if command -v zip >/dev/null; then rm -f "$2.zip"; zip -qry "$2.zip" "$1"; echo "  dist/$2.zip"
                else tar -czf "$2.tar.gz" "$1"; echo "  dist/$2.tar.gz"; fi)
}

for rid in "${RIDS[@]}"; do
  echo "== $rid"
  out=obj/publish/$rid
  rm -rf "$out"
  "$DOTNET" publish GTA6SaveEditor.csproj -c Release -r "$rid" --self-contained -o "$out" -v q -p:Version="$VERSION" \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
  name=GTA6SaveEditor-$VERSION-$rid
  rm -rf "dist/$name"
  case $rid in
    win-*)
      mkdir -p "dist/$name" && cp "$out/GTA6SaveEditor.exe" "dist/$name/" ;;
    osx-*)
      app="dist/$name/GTA6 SaveEditor.app"
      mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
      cp "$out"/* "$app/Contents/MacOS/"
      sed "s/@VERSION@/$NUMERIC/g" packaging/Info.plist > "$app/Contents/Info.plist"
      chmod +x "$app/Contents/MacOS/GTA6SaveEditor" ;;
    *)
      mkdir -p "dist/$name" && cp "$out/GTA6SaveEditor" "dist/$name/" && chmod +x "dist/$name/GTA6SaveEditor" ;;
  esac
  cp LICENSE "dist/$name/"
  pack "$name" "$name"
done
