# LatencyProbe — strip-clock display-latency QA fixture

Owns only `tests/LatencyProbe/`. No product code touched, no dependencies added.

## What it is

A Windows .NET 10 WPF fixture (zero NuGet dependencies) that paints a known
high-contrast black/white 16-cell strip clock on an explicitly selected
physical screen, plus a Python decoder (stdlib + locally present Pillow) that
reads the clock out of `adb -s <serial> exec-out screencap -p` captures.

Marker: `[G1=1][G0=0][D9..D0][C3..C0]` — 2 guard bits, low 10 bits of
`GetTickCount64()/10` (10-ms ticks, MSB first, wrap every 10.24 s), 4-bit
checksum `C = (D ^ D>>4 ^ D>>8) & 0xF` (XOR-fold over all 10 data bits, so any
single-bit tear is rejected). Strip geometry is fractions of the fixture
client area — left 0.05, right 0.95, top 0.40, bottom 0.60 — and the decoder
applies the same fractions to the *captured* image, so letterboxed captures
still decode.

## What the numbers mean (read this before quoting any number)

- **Screenshot RTT**: local `GetTickCount64()` delta around the adb call.
- **Display age**: `(recv_tick10 − marker_tick10) mod 1024 × 10 ms` — how old
  the tablet-visible frame was when adb returned it (fixture render + tablet
  decode/display + on-device screencap + adb transfer). Bounds are
  **[age − 10 ms, age]** (± one 10-ms quantum); ambiguous modulo 10.24 s, so
  keep the sampling span under ~5 s.
- This is a **screenshot-path delay bound**. It is **NOT camera
  glass-to-glass**. Never call it that.
- **p90** in both summaries uses nearest rank: sort valid samples and take the
  value at the one-based index `ceil(0.90 × count)` (eighth of eight, ninth of ten).

Invalid readings (low guard contrast, wrong guard polarity, checksum
mismatch — e.g. a frame caught mid-update) are **rejected and counted, never
interpolated**. No captured screen bytes are ever written to disk; decoding is
from an in-memory buffer.

## Exact invocations (run from the repo root `EkranKalem/`)

```powershell
# 1. List physical screens (index 0 = primary)
dotnet run --project tests/LatencyProbe/LatencyProbe.csproj -- --list

# 2. Fullscreen fixture on the primary screen (default)
dotnet run --project tests/LatencyProbe/LatencyProbe.csproj -- --screen 0
#    Second monitor: --screen 1.  Esc quits.  --seconds 60 auto-closes.

# 3. Windowed expected-display preview (eyeball QA ONLY, never a measurement)
dotnet run --project tests/LatencyProbe/LatencyProbe.csproj -- --window

# 4. Decoder self-test: wrap + invalid-frame round-trips, no adb, no screen
python tests/LatencyProbe/decode_latency.py --self-test

# 5. Physical QA (parent runs this): fixture on PC screen, tablet showing the
#    mirrored/streamed PC screen, then on the SAME PC:
python tests/LatencyProbe/decode_latency.py --serial <serial> --samples 20 --interval 0.5
```

Sample output row: `seq,marker_tick10,rtt_ms,age_ms,note`, followed by `#`
summary lines (median/p90 RTT and display-age, invalid count).

## Files

| File | Purpose |
|---|---|
| `LatencyProbe.csproj` | net10.0-windows, `UseWPF`, no package references |
| `Program.cs` | arg parsing, monitor select (primary default), `StripClock` renderer, `GetTickCount64` encoding |
| `decode_latency.py` | Pillow decoder, `GetTickCount64`-based age math, CSV benchmark loop, `--self-test` |
| `README.md` | this file |

## Guard rails respected

No control of the real tablet over ADB (screencap read only), no installs, no
drivers, no commits, no files outside `tests/LatencyProbe/`, no snapshot
retention of the user's screen.
