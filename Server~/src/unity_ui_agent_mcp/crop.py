"""Crop a rectangle out of the target mockup (PNG or JPG) and encode it as PNG.

Pure functions over image bytes: no Unity and no files, so they run in CI and in tests.
"""

from __future__ import annotations

import io

from PIL import Image


def crop_png(data: bytes, x: int, y: int, width: int, height: int) -> bytes:
    """Return the rectangle [x, y, width, height] of the image as PNG bytes, keeping alpha.

    Origin is top-left, in pixels of the source image. Raises ValueError when the rectangle is
    empty or does not fit inside the image.
    """
    if width < 1 or height < 1:
        raise ValueError(f"The crop size must be at least 1x1, got {width}x{height}.")
    if x < 0 or y < 0:
        raise ValueError(f"The crop origin must be inside the image, got x={x}, y={y}.")

    with Image.open(io.BytesIO(data)) as image:
        source_width, source_height = image.size
        if x + width > source_width or y + height > source_height:
            raise ValueError(
                f"The crop [{x}, {y}, {width}, {height}] does not fit the mockup ({source_width}x{source_height}). "
                "Use a region inside the image, with x + width and y + height at most the image size."
            )
        cropped = image.convert("RGBA").crop((x, y, x + width, y + height))

    out = io.BytesIO()
    cropped.save(out, format="PNG")
    return out.getvalue()
