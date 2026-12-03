"""Measure the capture-to-tablet pipeline on a changing Windows desktop at 120 fps target."""

import argparse
import pathlib
import re
import subprocess
import time

from tablet_support import ROOT, Tablet
from tablet_ui import check_reachability, running_companion


def check(tablet, exe):
    with running_companion(exe, high_rate=True) as pairing:
        check_reachability(tablet, pairing)
        probe = ROOT / "tests/LatencyProbe/bin/Debug/net10.0-windows/LatencyProbe.exe"
        with subprocess.Popen(
            [str(probe), "--screen", "0", "--seconds", "30"], cwd=ROOT
        ) as clock:
            try:
                tablet.open()
                tablet.enter_pairing_code(pairing, reuse_saved_pc=True)
                tablet.tap("Bağlan")
                tablet.wait_for("Kareyi dondur")
                pid = tablet.pid()
                deadline = time.monotonic() + 10
                while time.monotonic() < deadline:
                    logs = tablet.device(
                        "logcat", "-d", f"--pid={pid}", "-s", "EkranKalem:I", "*:S"
                    )
                    sample = re.search(
                        r"Video sample (\d+)ms submitted=(\d+) input=(\d+) superseded=(\d+)",
                        logs,
                    )
                    if sample:
                        elapsed, submitted, received, superseded = map(
                            int, sample.groups()
                        )
                        print(
                            f"MEASURED: {received * 1000 / elapsed:.1f} codec input/s, "
                            f"{submitted * 1000 / elapsed:.1f} Surface submissions/s; "
                            f"{superseded} superseded decoded frames. Not a panel presentation measurement."
                        )
                        assert submitted * 1000 / elapsed >= 110, (
                            "120 fps target missed the minimum sustained submission gate"
                        )
                        return
                    time.sleep(0.3)
                raise RuntimeError("Couldn't read a video sample from the tablet")
            finally:
                if clock.poll() is None:
                    clock.terminate()
                    clock.wait(timeout=6)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("serial")
    parser.add_argument("exe", type=pathlib.Path)
    args = parser.parse_args()
    tablet = Tablet(args.serial, package="dev.ekrankalem.qa")
    try:
        check(tablet, args.exe.resolve())
    finally:
        tablet.stop()
