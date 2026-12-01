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
