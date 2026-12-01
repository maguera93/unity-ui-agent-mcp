"""Image comparison between the target mockup and a render of the UI (SSIM).

Pure functions over image bytes: no Unity and no files, so they run in CI and in tests.
"""

from __future__ import annotations

import io

import numpy as np
from PIL import Image
from skimage.metrics import structural_similarity


def load_rgb(data: bytes) -> np.ndarray:
    """Decode PNG or JPG bytes into an RGB uint8 array of shape (height, width, 3)."""
    with Image.open(io.BytesIO(data)) as image:
        return np.asarray(image.convert("RGB"), dtype=np.uint8)


def pixel_diff(reference: bytes, rendered: bytes) -> float:
    """Mean difference per pixel channel, from 0 (identical) to 1 (every channel opposite).

    Both images must have the same size, as for ssim_score.
    """
    expected = load_rgb(reference)
    actual = load_rgb(rendered)
    if expected.shape != actual.shape:
        raise ValueError(
            f"Image sizes differ: reference is {expected.shape[1]}x{expected.shape[0]}, "
            f"rendered is {actual.shape[1]}x{actual.shape[0]}. Render at the target size first."
        )
    difference = np.abs(expected.astype(np.int16) - actual.astype(np.int16))
    return float(difference.mean() / 255.0)


def fit_to_size(data: bytes, width: int, height: int) -> bytes:
    """Resize an image to width x height (Lanczos) and return it as PNG bytes.

    Used to bring the mockup to the size of the render, so both can be compared pixel by pixel.
    An image that already has that size is re-encoded unchanged in content.
    """
    with Image.open(io.BytesIO(data)) as image:
        resized = image.convert("RGB").resize((width, height), Image.Resampling.LANCZOS)
    buffer = io.BytesIO()
    resized.save(buffer, format="PNG")
    return buffer.getvalue()


def align_reference(reference: bytes, rendered: bytes) -> bytes:
    """Return the mockup at the render's size, so the two can be compared.

    The render is what the UI produces at the target resolution, so it keeps its size and
    the mockup is scaled to match it. Returns the mockup unchanged when the sizes already match.
    """
    rendered_rgb = load_rgb(rendered)
    height, width = rendered_rgb.shape[:2]
    reference_rgb = load_rgb(reference)
    if reference_rgb.shape[:2] == (height, width):
        return reference
    return fit_to_size(reference, width, height)


def ssim_score(reference: bytes, rendered: bytes) -> float:
    """Structural similarity between two images of the same size, from -1 to 1 (1 = identical).

    Both images must have the same width and height; aligning them is the caller's job.
    Raises ValueError with the two sizes when they differ.
    """
    expected = load_rgb(reference)
    actual = load_rgb(rendered)
    if expected.shape != actual.shape:
        raise ValueError(
            f"Image sizes differ: reference is {expected.shape[1]}x{expected.shape[0]}, "
            f"rendered is {actual.shape[1]}x{actual.shape[0]}. Render at the target size first."
        )
    score = structural_similarity(expected, actual, channel_axis=2, data_range=255)
    return float(score)
