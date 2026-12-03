"""Measure the GPU's packed-RGB H.264 conversion without displaying a test window."""

import json
import subprocess


PATCH_RGB = [
    (0, 0, 0),
    (16, 16, 16),
    (235, 235, 235),
    (255, 255, 255),
    (255, 0, 0),
    (0, 255, 0),
    (0, 0, 255),
]
PATCH_EDGE = 64
WIDTH = len(PATCH_RGB) * PATCH_EDGE
HEIGHT = PATCH_EDGE


def pipe(args, raw):
    return subprocess.run(
        args, input=raw, capture_output=True, check=True, timeout=15
    ).stdout


def check():
    row = b"".join(
        bytes((blue, green, red, 255)) * PATCH_EDGE for red, green, blue in PATCH_RGB
    )
    encoded = pipe(
        [
            "ffmpeg",
            "-hide_banner",
            "-loglevel",
            "error",
            "-f",
            "rawvideo",
            "-pixel_format",
            "bgra",
            "-video_size",
            f"{WIDTH}x{HEIGHT}",
            "-i",
            "pipe:0",
            "-frames:v",
            "1",
            "-c:v",
            "h264_nvenc",
            "-preset",
            "p1",
            "-tune",
            "ull",
            "-zerolatency",
            "1",
            "-delay",
            "0",
            "-bf",
            "0",
            "-qp",
            "14",
            "-bsf:v",
            "h264_metadata=colour_primaries=1:transfer_characteristics=13:matrix_coefficients=5:video_full_range_flag=0",
            "-f",
            "h264",
            "pipe:1",
        ],
        row * HEIGHT,
    )
    metadata = json.loads(
        pipe(
            [
                "ffprobe",
                "-v",
                "error",
                "-show_entries",
                "stream=color_range,color_space,color_transfer,color_primaries,pix_fmt",
                "-of",
                "json",
                "pipe:0",
            ],
            encoded,
        )
    )["streams"][0]
    pixels = pipe(
        [
            "ffmpeg",
            "-hide_banner",
            "-loglevel",
            "error",
            "-f",
            "h264",
            "-i",
            "pipe:0",
            "-frames:v",
            "1",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgb24",
            "pipe:1",
        ],
        encoded,
    )
    assert len(pixels) == WIDTH * HEIGHT * 3
    actual = []
    for index, expected in enumerate(PATCH_RGB):
        offset = ((HEIGHT // 2) * WIDTH + index * PATCH_EDGE + PATCH_EDGE // 2) * 3
        rgb = tuple(pixels[offset : offset + 3])
        assert all(abs(wanted - got) <= 9 for wanted, got in zip(expected, rgb)), (
            expected,
            rgb,
        )
        actual.append(rgb)
    print(f"ENCODED SDR: {metadata}; decoded patch centers {actual}", flush=True)
    assert metadata["color_range"] == "tv" and metadata["color_space"] == "bt470bg", (
        metadata
    )
    assert (
        metadata["color_primaries"] == "bt709"
        and metadata["color_transfer"] == "iec61966-2-1"
    ), metadata
    print(f"PASS: NVENC packed SDR color and decoded patches: {metadata}; {actual}")


if __name__ == "__main__":
    check()
