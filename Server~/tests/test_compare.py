"""SSIM comparison: identical images score 1, different ones less, mismatched sizes are rejected."""

from __future__ import annotations

import io

import numpy as np
import pytest
from PIL import Image

from unity_ui_agent_mcp.compare import (
    align_reference,
    diff_heatmap,
    error_map,
    fit_to_size,
    load_rgb,
    pixel_diff,
    ssim_score,
    ssim_unit,
    worst_regions,
)


def _checkerboard(size: int = 16) -> np.ndarray:
    cells = (np.indices((size, size)).sum(axis=0) % 2) * 255
    return np.stack([cells, cells, cells], axis=2).astype(np.uint8)


def test_ssim_unit_clamps_negative_scores_to_zero() -> None:
    board = _checkerboard()
    inverted = 255 - board

    raw = ssim_score(_png(board), _png(inverted))
    clamped = ssim_unit(_png(board), _png(inverted))

    assert raw < 0.0
    assert clamped == 0.0


def test_ssim_unit_keeps_values_in_range_for_identical_images() -> None:
    image = _png(_gradient())

    assert ssim_unit(image, image) == pytest.approx(1.0)


def test_images_smaller_than_seven_pixels_get_an_actionable_error() -> None:
    tiny = _png(_gradient(6, 20))

    with pytest.raises(ValueError, match="6x20px.*7x7.*capture_game_view"):
        ssim_score(tiny, tiny)


def test_seven_pixel_images_are_accepted() -> None:
    image = _png(_gradient(7, 7))

    assert ssim_score(image, image) == pytest.approx(1.0)


def test_error_map_is_zero_where_images_match_and_one_where_opposite() -> None:
    reference = np.zeros((4, 6, 3), dtype=np.uint8)
    rendered = reference.copy()
    rendered[:, 3:] = 255

    error = error_map(_png(reference), _png(rendered))

    assert error.shape == (4, 6)
    assert np.allclose(error[:, :3], 0.0)
    assert np.allclose(error[:, 3:], 1.0)


def test_diff_heatmap_is_black_for_identical_and_bright_for_different() -> None:
    image = _png(_gradient())
    other = _png(255 - _gradient())

    same = load_rgb(diff_heatmap(image, image))
    different = load_rgb(diff_heatmap(image, other))

    assert same.max() == 0
    assert different.max() > 200


def test_worst_regions_orders_by_total_error_and_limits_count() -> None:
    reference = np.zeros((40, 60, 3), dtype=np.uint8)
    rendered = reference.copy()
    rendered[2:10, 2:10] = 255            # 8x8 block, full error (64 px)
    rendered[20:23, 30:40] = 128          # 3x10 block, half error (30 px)

    regions = worst_regions(_png(reference), _png(rendered), count=5, threshold=0.1)

    assert [r["pixels"] for r in regions] == [64, 30]
    first = regions[0]
    assert (first["x"], first["y"], first["width"], first["height"]) == (2, 2, 8, 8)
    assert first["mean_error"] == pytest.approx(1.0)
    assert first["total_error"] == pytest.approx(64.0)
    assert len(worst_regions(_png(reference), _png(rendered), count=1, threshold=0.1)) == 1


def test_worst_regions_is_empty_for_identical_and_rejects_bad_arguments() -> None:
    image = _png(_gradient())

    assert worst_regions(image, image) == []
    with pytest.raises(ValueError, match="count"):
        worst_regions(image, image, count=0)
    with pytest.raises(ValueError, match="threshold"):
        worst_regions(image, image, threshold=1.5)


def test_heatmap_rejects_size_mismatch() -> None:
    with pytest.raises(ValueError, match="sizes differ"):
        diff_heatmap(_png(_gradient(64, 48)), _png(_gradient(32, 24)))


def test_pixel_diff_is_zero_for_identical_and_one_for_opposite() -> None:
    image = _gradient()

    assert pixel_diff(_png(image), _png(image)) == pytest.approx(0.0)
    assert pixel_diff(_png(np.zeros_like(image)), _png(np.full_like(image, 255))) == pytest.approx(1.0)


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


def test_align_reference_scales_mockup_to_render_size() -> None:
    mockup = _png(_gradient(1920 // 10, 1080 // 10))
    render = _png(_gradient(192, 108))

    aligned = align_reference(mockup, render)

    assert load_rgb(aligned).shape == (108, 192, 3)
    assert ssim_score(aligned, render) > 0.5


def test_align_reference_keeps_matching_size_untouched() -> None:
    mockup = _png(_gradient())
    render = _png(_gradient())

    assert align_reference(mockup, render) is mockup


def test_fit_to_size_returns_png_of_requested_size() -> None:
    resized = fit_to_size(_png(_gradient(64, 48)), 32, 24)

    assert load_rgb(resized).shape == (24, 32, 3)


def test_jpeg_is_accepted() -> None:
    buffer = io.BytesIO()
    Image.fromarray(_gradient(), mode="RGB").save(buffer, format="JPEG", quality=95)
    jpeg = buffer.getvalue()

    assert ssim_score(jpeg, _png(_gradient())) > 0.9
