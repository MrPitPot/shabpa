#!/bin/bash
# Builds installer/ShabpaSetup.exe: publishes the app, packs it into one Brotli payload and embeds that in the setup.
set -e
cd "$(dirname "$0")"
VERSION=3.20.49
APP=obj/installer/app
# Enable only when every pinned optional movie has been uploaded and verified over public HTTPS.
themeArgs=()
if [ "${SHABPA_SLIM_THEMES:-1}" = "1" ]; then
  python tools/update/verify-theme-assets.py
  themeArgs+=("-p:SlimThemeInstaller=true")
fi
rm -rf obj/installer && mkdir -p obj/installer
dotnet publish src/Shabpa/Shabpa.csproj -c Release -r win-x64 --self-contained false -p:DebugType=none "${themeArgs[@]}" -o "$APP" -nologo -v q
# Symbol-reading helper the ETW library ships but Shabpa never uses (it only reads live network events).
rm -f "$APP/amd64/msdia140.dll"
dotnet run --project tools/Packer -c Release -- "$APP" "$VERSION" obj/installer/payload.bin
# The installer is a .NET Framework 4.7.2 exe (built into Windows 10 1803+): a single file, nothing to install first.
payload_path="$PWD/obj/installer/payload.bin"
if command -v cygpath >/dev/null; then payload_path=$(cygpath -w "$payload_path"); fi
dotnet build src/Setup/Setup.csproj -c Release -nologo -v q -p:PayloadFile="$payload_path"
mkdir -p installer
cp src/Setup/bin/Release/net472/ShabpaSetup.exe installer/ShabpaSetup.exe
# Each official delta must come from an exact retained release app inventory, never a guessed version.
rm -f installer/deltas.json
if [ -n "${SHABPA_DELTA_BASE_DIR:-}" ] && [ -n "${SHABPA_DELTA_BASE_VERSION:-}" ]; then
  bash tools/update/build-delta-installer.sh "$SHABPA_DELTA_BASE_DIR" "$SHABPA_DELTA_BASE_VERSION" "$APP" "$VERSION" installer
fi
# Published next to the installer so anyone can check the download is the original file.
(cd installer && sha256sum ShabpaSetup.exe > ShabpaSetup.exe.sha256)
# Signed update manifest for the mirrors (GitHub, shabpa.ir, dl.shabpa.ir). Without SHABPA_SIGN_KEY it is left unsigned.
bash tools/update/make-manifest.sh installer/ShabpaSetup.exe "$VERSION" installer
ls -la installer/
cat installer/ShabpaSetup.exe.sha256
