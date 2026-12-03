"""LatencyProbe decoder: read the WPF strip clock from a tablet screencap.

Reads clocks through ``adb -s <serial> exec-out screencap -p`` only.
Never drives input, never installs anything, never writes the captured
screen to disk (all decoding is from an in-memory buffer).

What is reported (and what is NOT claimed):
  * screenshot RTT: local GetTickCount64() delta around the adb call.
  * display age: (receive_tick10 - marker_tick10) mod 1024, in ms.
    This is how old the tablet-visible frame was when adb returned it:
    fixture render + tablet decode/display + on-device screencap + adb
    transfer. It is a screenshot-path delay bound, NOT camera
    glass-to-glass. Never call it that.
  * bounds: age_quantum = +/-10 ms marker quantum; the true photon age is
    within [age - 10ms, age]. Measurement is ambiguous modulo 10.24 s, so
    keep the sampling interval well under ~5 s.

Marker layout (must match Program.cs):
  16 cells [G1=1][G0=0][D9..D0][C3..C0], geometry as fractions of the
  CAPTURED image (so letterboxed captures still decode):
    STRIP_LEFT/RIGHT/TOP/BOTTOM = 0.05/0.95/0.40/0.60
  D = low 10 bits of tick_ms // 10, MSB first. C = XOR-fold checksum
  (D ^ D>>4 ^ D>>8) & 0xF covering all 10 data bits, so any single-bit
  tear flips C.
  A frame is INVALID when: guard contrast too low, guard polarity wrong,
  or checksum mismatch (e.g. caught mid-update). Invalid frames are
  counted and rejected, never interpolated.

Requires: Python 3.9+ stdlib + Pillow (already present on this machine;
nothing is added to the product).
"""

from __future__ import annotations

import argparse
import ctypes
import io
import math
import statistics
import subprocess
import sys
import time

try:
    from PIL import Image
except ImportError:  # pragma: no cover
    print(
        "ERROR: Pillow is required (already present on this machine).", file=sys.stderr
    )
    raise

STRIP_LEFT, STRIP_RIGHT = 0.05, 0.95
STRIP_TOP, STRIP_BOTTOM = 0.40, 0.60
DATA_BITS = 10
TOTAL_CELLS = 16
TICK_MS = 10
WRAP_TICKS = 1 << DATA_BITS  # 1024 ticks = 10.24 s
MIN_GUARD_SEPARATION = 40  # mean luminance gap required between guard cells
PATCH_RADIUS = 3  # sample patch half-size around each cell center


def get_tick_ms() -> int:
    """Local GetTickCount64(); decoder must run on the same PC as the fixture."""
    get_tick_count = ctypes.windll.kernel32.GetTickCount64  # type: ignore[attr-defined]
    get_tick_count.restype = ctypes.c_ulonglong
    return get_tick_count()


def checksum(data10: int) -> int:
    """XOR-fold over all 10 data bits: any single-bit tear flips C."""
    return (data10 ^ (data10 >> 4) ^ (data10 >> 8)) & 0xF


def encode_cells(data10: int) -> list[int]:
    cells = [1, 0]
    cells += [(data10 >> b) & 1 for b in range(DATA_BITS - 1, -1, -1)]
    check = checksum(data10)
    cells += [(check >> b) & 1 for b in range(3, -1, -1)]
    return cells


def _lum(pixel) -> float:
    if isinstance(pixel, (tuple, list)):
        r, g, b = pixel[0], pixel[1], pixel[2]
        return 0.299 * r + 0.587 * g + 0.114 * b
    return float(pixel)


def _patch_mean(img: "Image.Image", cx: float, cy: float) -> float:
    px = img.load()
    assert px is not None
    vals = []
    for dy in range(-PATCH_RADIUS, PATCH_RADIUS + 1):
        for dx in range(-PATCH_RADIUS, PATCH_RADIUS + 1):
            vals.append(
                _lum(
                    px[
                        min(max(int(cx) + dx, 0), img.width - 1),
                        min(max(int(cy) + dy, 0), img.height - 1),
                    ]
                )
            )
    return sum(vals) / len(vals)


def decode_image(img: "Image.Image") -> int | None:
    """Decode the strip clock; return tick10 (0..1023) or None if invalid."""
    img = img.convert("RGB")
    w, h = img.size
    sx, ex = w * STRIP_LEFT, w * STRIP_RIGHT
    sy, ey = h * STRIP_TOP, h * STRIP_BOTTOM
    cell_w = (ex - sx) / TOTAL_CELLS
    cy = (sy + ey) / 2
    means = [_patch_mean(img, sx + (i + 0.5) * cell_w, cy) for i in range(TOTAL_CELLS)]

    guard_w, guard_b = means[0], means[1]
    if guard_w - guard_b < MIN_GUARD_SEPARATION:
        return None  # unreadable exposure / wrong region, reject
    threshold = (guard_w + guard_b) / 2
    bits = [1 if m > threshold else 0 for m in means]
    if bits[0] != 1 or bits[1] != 0:
        return None  # guard polarity wrong, reject
    data10 = 0
    for b in bits[2:12]:
        data10 = (data10 << 1) | b
    check = 0
    for b in bits[12:16]:
        check = (check << 1) | b
    if check != checksum(data10):
        return None  # torn read or corruption, reject
    return data10


def decode_png_bytes(
    raw: bytes, bounds: tuple[int, int, int, int] | None = None
) -> int | None:
    with Image.open(io.BytesIO(raw)) as screen:
        if bounds is None:
            return decode_image(screen)
        left, top, right, bottom = bounds
        if not (
            0 <= left < right <= screen.width and 0 <= top < bottom <= screen.height
        ):
            return None
        return decode_image(screen.crop(bounds))


def screencap_png(serial: str, timeout: float = 20.0) -> tuple[bytes, int, int]:
    """Run adb screencap; return (png_bytes, send_tick_ms, recv_tick_ms)."""
    send_tick = get_tick_ms()
    proc = subprocess.run(
        ["adb", "-s", serial, "exec-out", "screencap", "-p"],
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        timeout=timeout,
    )
    recv_tick = get_tick_ms()
    if proc.returncode != 0:
        raise RuntimeError(
            f"adb screencap failed: {proc.stderr.decode('utf-8', 'replace')[:300]}"
        )
    return proc.stdout, send_tick, recv_tick


def age_ms(marker_tick10: int, recv_tick_ms: int) -> int:
    return (((recv_tick_ms // TICK_MS) - marker_tick10) % WRAP_TICKS) * TICK_MS


def nearest_rank_percentile(samples: list[int], percentile: int) -> int:
    """Return the observed value at rank ceil(p / 100 × sample count), starting at one."""
    rank = math.ceil(percentile * len(samples) / 100)
    return sorted(samples)[rank - 1]


def _strip_rect(width: int, height: int) -> tuple[float, float, float, float]:
    """Fixture strip rect, same fractions as Program.cs and decode_image."""
    return (
        width * STRIP_LEFT,
        width * STRIP_RIGHT,
        height * STRIP_TOP,
        height * STRIP_BOTTOM,
    )


def synth_strip(data10: int, width: int = 960, height: int = 200) -> "Image.Image":
    """Synthetic strip for --self-test (no user screen involved).

    Replicates the fixture: black field, 16 cells inside the fractional
    strip rect, so decode_image reads it exactly as it reads a capture."""
    img = Image.new("RGB", (width, height), (0, 0, 0))
    px = img.load()
    assert px is not None
    cells = encode_cells(data10)
    sx, ex, sy, ey = _strip_rect(width, height)
    cw = (ex - sx) / TOTAL_CELLS
    for i, bit in enumerate(cells):
        v = 255 if bit else 0
        for y in range(int(sy), int(ey)):
            for x in range(int(sx + i * cw), int(sx + (i + 1) * cw)):
                px[x, y] = (v, v, v)
    return img


def corrupted(img: "Image.Image", cell: int = 4) -> "Image.Image":
    """Flip one data cell to simulate a torn read."""
    out = img.copy()
    px = out.load()
    assert px is not None
    sx, ex, sy, ey = _strip_rect(out.width, out.height)
    cw = (ex - sx) / TOTAL_CELLS
    x0, x1 = int(sx + cell * cw), int(sx + (cell + 1) * cw)
    mid_y = int((sy + ey) / 2)
    white = _lum(px[(x0 + x1) // 2, mid_y]) > 128
    v = (0, 0, 0) if white else (255, 255, 255)
    for y in range(int(sy), int(ey)):
        for x in range(x0, x1):
            px[x, y] = v
    return out


def self_test() -> int:
    failures = 0

    def check(name: str, cond: bool) -> None:
        nonlocal failures
        print(("PASS" if cond else "FAIL") + f": {name}")
        if not cond:
            failures += 1

    # Round-trip every 64th value + edges.
    values = [0, 1, 15, 16, 511, 512, 1022, 1023] + list(range(0, 1024, 64))
    ok = all(decode_image(synth_strip(v, 960, 200)) == v for v in values)
    check(f"round-trip {len(values)} values incl. edges", ok)

    # Wrap: 1023 -> 0 boundary decodes on both sides.
    check(
        "wrap boundary 1023/0",
        decode_image(synth_strip(1023)) == 1023
        and decode_image(synth_strip(0)) == 0
        and decode_image(synth_strip(1023)) is not None,
    )
    # Age across wrap: recv just after wrap, marker just before wrap.
    recv = (1023 * TICK_MS) + WRAP_TICKS * TICK_MS + 30  # 30 ms after wrap
    check("age across wrap == 260 ms", age_ms(1000, recv) == 260)

    # Invalid frames rejected: EVERY single-cell tear across sample values
    # (proves the XOR-fold covers all 10 data bits), flat gray, mirroring.
    tear_vals = (0, 77, 300, 512, 1023)
    torn_ok = all(
        decode_image(corrupted(synth_strip(v), cell)) is None
        for v in tear_vals
        for cell in range(2, 12)
    )
    check(f"all single-cell tears rejected ({len(tear_vals)}x10)", torn_ok)
    gray = Image.new("RGB", (960, 200), (128, 128, 128))
    check("flat-gray frame rejected", decode_image(gray) is None)
    inv = synth_strip(300).transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    check("mirrored (guard polarity) frame rejected", decode_image(inv) is None)

    # Small capture still decodes (letterboxed/quarter-res path).
    check("low-res 480x100 decodes", decode_image(synth_strip(421, 480, 100)) == 421)
    with Image.new("RGB", (540, 140), (30, 34, 45)) as tablet, io.BytesIO() as raw:
        tablet.paste(synth_strip(421, 480, 100), (25, 18))
        tablet.save(raw, "PNG")
        check(
            "known video viewport excludes tablet margins",
            decode_png_bytes(raw.getvalue(), (25, 18, 505, 118)) == 421,
        )

    print("SELF-TEST " + ("PASS" if failures == 0 else f"{failures} FAILURES"))
    return 0 if failures == 0 else 1


def main() -> int:
    ap = argparse.ArgumentParser(
        description="Read tablet-visible latency markers via ADB screenshots."
    )
    ap.add_argument("--serial", help="adb device serial (required unless --self-test)")
    ap.add_argument("--samples", type=int, default=20)
    ap.add_argument("--min-valid", type=int, default=1)
    ap.add_argument(
        "--bounds",
        type=int,
        nargs=4,
        metavar=("LEFT", "TOP", "RIGHT", "BOTTOM"),
        help="Tablet video viewport from UI hierarchy, excluding system bars and letterboxing",
    )
    ap.add_argument(
        "--interval",
        type=float,
        default=0.5,
        help="seconds between captures (keep total span < ~5 s vs 10.24 s wrap)",
    )
    ap.add_argument(
        "--self-test",
        action="store_true",
        help="synthetic round-trip/wrap/invalid-frame checks, no adb, no screen data",
    )
    args = ap.parse_args()

    if args.self_test:
        return self_test()
    if not args.serial:
        ap.error("--serial is required (or use --self-test)")
    if not 1 <= args.min_valid <= args.samples:
        ap.error("--min-valid must be between one and the number of samples")

    valid_ages: list[int] = []
    rtts: list[int] = []
    invalid = 0
    print("seq,marker_tick10,rtt_ms,age_ms,note")
    for seq in range(args.samples):
        try:
            raw, send_tick, recv_tick = screencap_png(args.serial)
        except Exception as exc:  # noqa: BLE001 — report per-sample, keep going
            print(f"{seq},,,,{exc}")
            invalid += 1
            continue
        rtt = recv_tick - send_tick
        marker = decode_png_bytes(raw, tuple(args.bounds) if args.bounds else None)
        # raw PNG bytes are dropped here; nothing is written to disk.
        if marker is None:
            print(f"{seq},,INVALID,,rejected-checksum-or-guard")
            invalid += 1
        else:
            a = age_ms(marker, recv_tick)
            valid_ages.append(a)
            rtts.append(rtt)
            print(f"{seq},{marker},{rtt},{a},ok")
        if seq < args.samples - 1:
            time.sleep(args.interval)

    n_valid = len(valid_ages)
    print(
        f"# valid={n_valid}/{args.samples} invalid={invalid} (rejected, not interpolated)"
    )
    if valid_ages:
        print(
            f"# rtt_ms median={statistics.median(rtts):.0f} "
            f"p90={nearest_rank_percentile(rtts, 90)}"
        )
        print(
            f"# display-age_ms median={statistics.median(valid_ages):.0f} "
            f"p90={nearest_rank_percentile(valid_ages, 90)} "
            f"quantum=+-{TICK_MS}ms wrap={WRAP_TICKS * TICK_MS}ms"
        )
        print(
            "# NOTE: display-age is the screenshot-path delay bound "
            "(fixture render + tablet decode/display + screencap + adb). "
            "It is NOT camera glass-to-glass."
        )
    return 0 if n_valid >= args.min_valid else 1


if __name__ == "__main__":
    raise SystemExit(main())
