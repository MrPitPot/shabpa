#!/usr/bin/env python3
"""Fail closed before making slim public installer; verify each pinned asset at Arvan."""
import re, hashlib, sys, urllib.request
from pathlib import Path
source = (Path(__file__).resolve().parents[2] / 'src/Shabpa/Core/ThemeMediaAssets.cs').read_text()
base = re.search(r'BaseAddress = "([^"]+)"', source).group(1)
assets = re.findall(r'new\("([^"]+)", "([^"]+)", (\d+), "([0-9a-f]{64})",', source)
if len(assets) != 15 or base != "https://shabpa-dl.s3.ir-central1.arvanstorage.ir/themes/v2/":
    sys.exit("Missing or invalid pinned theme catalog")
for key, name, expected_size, expected_hash in assets:
    expected_size = int(expected_size)
    if name != f"{key}-{expected_hash[:16]}.shabtheme":
        sys.exit(f"Invalid immutable filename: {key}")
    with urllib.request.urlopen(base + name, timeout=180) as response:
        if response.status != 200 or response.geturl() != base + name:
            sys.exit(f"Wrong public response: {key}")
        SHA = hashlib.sha256()
        total = 0
        while chunk := response.read(65536):
            total += len(chunk)
            if total > expected_size:
                sys.exit(f"Too many bytes for {key}")
            SHA.update(chunk)
        if total != expected_size or SHA.hexdigest() != expected_hash:
            sys.exit(f"Remote asset mismatch: {key}")
        print(f"Verified {key} ({total} bytes)", flush=True)
