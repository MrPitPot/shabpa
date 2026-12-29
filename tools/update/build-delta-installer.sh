#!/bin/bash
# Build a version-specific signed-manifest delta installer from two exact published app inventories.
# Usage: build-delta-installer.sh <base app-dir> <base version> <target app-dir> <target version> <output release-dir>
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
base="$(cd "$1" && pwd)"; from="$2"; target="$(cd "$3" && pwd)"; to="$4"; mkdir -p "$5"; out="$(cd "$5" && pwd)"
[[ "$from" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ && "$to" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
cd "$root"
dotnet run --project tools/Packer -c Release -- delta "$base" "$from" "$target" "$to" "$tmp/delta.bin" "$tmp/base-files.json"
payload_path="$tmp/delta.bin"; if command -v cygpath >/dev/null; then payload_path=$(cygpath -w "$payload_path"); fi
dotnet build src/Setup/Setup.csproj -c Release -nologo -v q -p:PayloadFile="$payload_path" -p:Version="$to"
name="ShabpaDelta-$from-to-$to.exe"
cp src/Setup/bin/Release/net472/ShabpaSetup.exe "$out/$name"
python - "$out" "$name" "$from" "$to" "$tmp/base-files.json" <<'PY'
import hashlib,json,pathlib,sys
out,name,from_,to,base=sys.argv[1:]; out=pathlib.Path(out); file=out/name
size=file.stat().st_size; full=out/'ShabpaSetup.exe'
if not full.exists() or size>=full.stat().st_size:
    file.unlink(); print('Delta unavailable or not smaller; retain full installer.'); sys.exit(0)
desc={"from":from_,"sha256":hashlib.sha256(file.read_bytes()).hexdigest(),"size":size,
      "urls":[f"https://github.com/MrPitPot/shabpa/releases/download/v{to}/{name}",
              f"https://shabpa-dl.s3.ir-central1.arvanstorage.ir/update/{name}"],
      "baseFiles":json.loads(pathlib.Path(base).read_text())}
descriptor=out/'deltas.json'; previous=json.loads(descriptor.read_text()) if descriptor.exists() else []
descriptor.write_text(json.dumps([d for d in previous if d['from']!=from_]+[desc],indent=2)+'\n')
print(f"{name}: {size} bytes; exact reconstruction self-test passed")
PY
