#!/usr/bin/env python3
"""Private winter artwork staging helper: verify the TWO exact user-approved clips.
No network, no installer, no release. The source patch does not contain the MP4 binaries."""
import argparse
import hashlib
import pathlib
import shutil
import subprocess
import tempfile
import json

ASSETS = {
    "christmas": (5100575, "3673e6f08c42b8b4c711886b93cc92c5a3d30533af419736a0160d0dd70b27a0", 23.5),
    "snowfall": (8104105, "3ef1370ffdcc43a4b9b7b5a4d4361e59192639f175272ff3c267ebd077ee05c8", 22.6),
}

def verify(name, path):
    size, expected, duration = ASSETS[name]
    if path.stat().st_size != size or hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        raise SystemExit(f"{name}: exact approved file not provided; refusing to stage")
    data = json.loads(subprocess.check_output([
        "ffprobe", "-v", "error", "-show_entries", "stream=codec_name,width,height,r_frame_rate,duration,codec_type", "-of", "json", str(path)]))
    streams = data["streams"]
    if len(streams) != 1 or streams[0].get("codec_type") != "video":
        raise SystemExit(f"{name}: unexpected stream or audio")
    stream = streams[0]
    if (stream.get("codec_name"), stream.get("width"), stream.get("height"), stream.get("r_frame_rate")) != ("h264", 1280, 640, "30/1") or abs(float(stream["duration"]) - duration) > 0.01:
        raise SystemExit(f"{name}: unexpected video format")

def main():
    parser = argparse.ArgumentParser()
    for name in ASSETS:
        parser.add_argument("--" + name, type=pathlib.Path, required=True)
    parser.add_argument("--assets", type=pathlib.Path, required=True, help="Isolated Shabpa Assets directory")
    args = parser.parse_args()
    for name in ASSETS:
        verify(name, getattr(args, name))
    args.assets.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as dir:
        staged = pathlib.Path(dir)
        for name in ASSETS:
            src = getattr(args, name)
            stem = f"{name}-cinematic-v1"
            shutil.copyfile(src, staged / (stem + ".mp4"))
            # A matching still underlay stays present throughout decoder startup and is used on fallback.
            subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(src), "-frames:v", "1", "-q:v", "2", str(staged / (stem + ".jpg"))], check=True)
        for path in staged.iterdir():
            shutil.copyfile(path, args.assets / path.name)
    for name in ASSETS:
        for ext in ("mp4", "jpg"):
            asset = args.assets / f"{name}-cinematic-v1.{ext}"
            print(f"{asset.name}: {asset.stat().st_size} bytes, sha256 {hashlib.sha256(asset.read_bytes()).hexdigest()}")

if __name__ == "__main__":
    main()
