"""Package already rendered frames; no filters, retouching, or glass effects."""
import hashlib
import sys
from pathlib import Path
from PIL import Image

frames_dir, destination = map(Path, sys.argv[1:])
paths = sorted(frames_dir.glob("f[0-9][0-9][0-9].png"))
assert len(paths) == 64
frames = []
for path in paths:
    with Image.open(path) as im:
        frames.append(im.convert("RGB"))
assert all(f.size == (736, 498) for f in frames)
frames[0].save(destination, format="WEBP", save_all=True, append_images=frames[1:],
               duration=70, loop=0, lossless=True, method=4)
with Image.open(destination) as result:
    assert result.n_frames == len(frames) and result.info["loop"] == 0
    for i, original in enumerate(frames):
        result.seek(i)
        assert result.convert("RGB").tobytes() == original.tobytes()
for path in (destination, frames_dir / "edge.png"):
    print(path.name, path.stat().st_size, hashlib.sha256(path.read_bytes()).hexdigest())
