"""Verify all Windows bitrate profiles reach the connected tablet's AVC decoder."""

import argparse
import pathlib
import time

from tablet_support import Tablet
from tablet_ui import running_companion


def check(tablet, exe):
    for quality in (None, "compact", "detail"):
        with running_companion(exe, quality=quality) as pairing:
            tablet.open()
            tablet.enter_pairing_code(pairing, reuse_saved_pc=True)
            tablet.tap("Bağlan")
            tablet.wait_for("Kareyi dondur")
            pid = tablet.pid()
            started = time.monotonic()
            while time.monotonic() - started < 10:
                logs = tablet.device(
                    "logcat", "-d", f"--pid={pid}", "-s", "EkranKalem:I", "*:S"
                )
                if "First frame " in logs and "Video sample " in logs:
                    break
                time.sleep(0.2)
            else:
                raise RuntimeError(
                    f"Profile {quality or 'balanced'} did not deliver a five-second decoder sample"
                )
            tablet.assert_control("Bağlantıyı kes", enabled=True)
            tablet.tap("Bağlantıyı kes")
            print(
                f"PASS: {quality or 'balanced'} profile published and decoded on Tab S11",
                flush=True,
            )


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
