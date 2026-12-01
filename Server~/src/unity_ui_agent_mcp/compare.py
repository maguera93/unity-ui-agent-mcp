"""Image comparison between the target mockup and a render of the UI (SSIM).

Pure functions over image bytes: no Unity and no files, so they run in CI and in tests.
"""

from __future__ import annotations

import io

import numpy as np
from PIL import Image
from skimage import measure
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


def error_map(reference: bytes, rendered: bytes) -> np.ndarray:
    """Per-pixel error in 0..1: mean absolute difference over the RGB channels.

    Returns a float array of shape (height, width). Both images must have the same size.
    """
    expected = load_rgb(reference)
    actual = load_rgb(rendered)
    if expected.shape != actual.shape:
        raise ValueError(
            f"Image sizes differ: reference is {expected.shape[1]}x{expected.shape[0]}, "
            f"rendered is {actual.shape[1]}x{actual.shape[0]}. Render at the target size first."
        )
    difference = np.abs(expected.astype(np.int16) - actual.astype(np.int16))
    return difference.mean(axis=2) / 255.0


def worst_regions(
    reference: bytes, rendered: bytes, count: int = 5, threshold: float = 0.1
) -> list[dict[str, float | int]]:
    """The `count` regions with the most total error, largest first.

    A region is a connected group of pixels whose error is at least `threshold` (0..1).
    Each entry has x, y, width, height (pixels, top-left origin), `pixels` (area),
    `mean_error` and `total_error` (sum of the per-pixel error inside the region, 0..pixels).
    Returns an empty list when nothing reaches the threshold.
    """
    if count < 1:
        raise ValueError("count must be at least 1.")
    if not 0.0 <= threshold <= 1.0:
        raise ValueError("threshold must be between 0 and 1.")

    error = error_map(reference, rendered)
    mask = error >= threshold
    labels = measure.label(mask, connectivity=2)

    regions: list[dict[str, float | int]] = []
    for region in measure.regionprops(labels, intensity_image=error):
        min_row, min_col, max_row, max_col = region.bbox
        values = region.image_intensity[region.image]
        regions.append(
            {
                "x": int(min_col),
                "y": int(min_row),
                "width": int(max_col - min_col),
                "height": int(max_row - min_row),
                "pixels": int(region.area),
                "mean_error": float(values.mean()),
                "total_error": float(values.sum()),
            }
        )
    regions.sort(key=lambda item: item["total_error"], reverse=True)
    return regions[:count]


def diff_heatmap(reference: bytes, rendered: bytes) -> bytes:
    """PNG heat map of the error: black where the images match, through red, to yellow where they differ most.

    The colour ramp is linear in the error, so the same colour always means the same difference.
    """
    error = error_map(reference, rendered)
    red = np.clip(error * 2.0, 0.0, 1.0)
    green = np.clip(error * 2.0 - 1.0, 0.0, 1.0)
    rgb = np.stack([red, green, np.zeros_like(error)], axis=2)
    buffer = io.BytesIO()
    Image.fromarray((rgb * 255).astype(np.uint8), mode="RGB").save(buffer, format="PNG")
    return buffer.getvalue()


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


# skimage's SSIM uses 7x7 windows by default and fails on smaller images.
MIN_SSIM_SIDE = 7


def ssim_score(reference: bytes, rendered: bytes) -> float:
    """Structural similarity between two images of the same size, from -1 to 1 (1 = identical).

    The raw SSIM can be negative for images that are anti-correlated; use ssim_unit for 0..1.
    Both images must have the same width and height; aligning them is the caller's job.
    Raises ValueError with an actionable message when the sizes differ or an image is smaller
    than MIN_SSIM_SIDE pixels on either side.
    """
    expected = load_rgb(reference)
    actual = load_rgb(rendered)
    if expected.shape != actual.shape:
        raise ValueError(
            f"Image sizes differ: reference is {expected.shape[1]}x{expected.shape[0]}, "
            f"rendered is {actual.shape[1]}x{actual.shape[0]}. Render at the target size first."
        )
    height, width = expected.shape[:2]
    if height < MIN_SSIM_SIDE or width < MIN_SSIM_SIDE:
        raise ValueError(
            f"Image is {width}x{height}px; SSIM needs at least {MIN_SSIM_SIDE}x{MIN_SSIM_SIDE}px. "
            "Capture the UI at a larger size (pass width and height to capture_game_view)."
        )
    score = structural_similarity(expected, actual, channel_axis=2, data_range=255)
    return float(score)


def ssim_unit(reference: bytes, rendered: bytes) -> float:
    """ssim_score clamped to 0..1: 1 = identical, 0 = no structural similarity or worse.

    Negative SSIM values (anti-correlated images) are reported as 0, so the result never goes
    below zero. The raw value is still available from ssim_score.
    """
    return max(0.0, min(1.0, ssim_score(reference, rendered)))
