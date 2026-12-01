"""SSIM comparison: identical images score 1, different ones less, mismatched sizes are rejected."""

from __future__ import annotations

import io

import numpy as np
import pytest
from PIL import Image

from unity_ui_agent_mcp.compare import ssim_score


def _png(array: np.ndarray) -> bytes:
    buffer = io.BytesIO()
    Image.fromarray(array, mode="RGB").save(buffer, format="PNG")
    return buffer.getvalue()


def _gradient(width: int = 64, height: int = 48) -> np.ndarray:
    xs = np.linspace(0, 255, width, dtype=np.uint8)
    row = np.tile(xs, (height, 1))
    return np.stack([row, row[::-1], np.full_like(row, 90)], axis=2)


def test_identical_images_score_one() -> None:
    image = _png(_gradient())

    assert ssim_score(image, image) == pytest.approx(1.0)


def test_different_images_score_lower() -> None:
    reference = _gradient()
    shifted = np.roll(reference, 20, axis=1)
    inverted = 255 - reference

    same = ssim_score(_png(reference), _png(reference))
    other = ssim_score(_png(reference), _png(shifted))
    very_other = ssim_score(_png(reference), _png(inverted))

    assert same > other > -1.0
    assert same > very_other


def test_size_mismatch_is_rejected_with_both_sizes() -> None:
    small = _png(_gradient(64, 48))
    large = _png(_gradient(128, 96))

    with pytest.raises(ValueError, match="64x48.*128x96"):
        ssim_score(small, large)


def test_jpeg_is_accepted() -> None:
    buffer = io.BytesIO()
    Image.fromarray(_gradient(), mode="RGB").save(buffer, format="JPEG", quality=95)
    jpeg = buffer.getvalue()

    assert ssim_score(jpeg, _png(_gradient())) > 0.9
