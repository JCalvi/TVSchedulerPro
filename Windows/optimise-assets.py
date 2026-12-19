"""Optimise packaged images, keeping filenames, dimensions and PNG pixels."""
from pathlib import Path
from io import BytesIO
import sys
from PIL import Image, ImageChops

root = Path(sys.argv[1])
for path in sorted(root.rglob("*")):
    if path.suffix.lower() not in (".png", ".jpg", ".jpeg"):
        continue
    original = path.read_bytes()
    with Image.open(BytesIO(original)) as im:
        if getattr(im, "n_frames", 1) != 1:
            continue
        out = BytesIO()
        if im.format == "PNG":
            im.save(out, format="PNG", optimize=True, **{k: im.info[k] for k in ("icc_profile", "transparency", "dpi") if k in im.info})
            with Image.open(out) as check:
                if check.convert("RGBA").tobytes() != im.convert("RGBA").tobytes():
                    continue
        elif im.format == "JPEG" and path.name == "background.jpg":
            im.save(out, format="JPEG", quality=88, optimize=True, progressive=True, subsampling=0, **{k: im.info[k] for k in ("icc_profile", "exif") if k in im.info})
        else:
            continue
        data = out.getvalue()
        if len(data) < len(original):
            path.write_bytes(data)
            print(f"{path.relative_to(root)}: {len(original)} -> {len(data)} ({len(original)-len(data)} saved)")
