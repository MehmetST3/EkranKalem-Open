"""Verify a Tab S11 finger gesture reaches Windows, without using the saved PC."""

import subprocess
import sys

from tablet_support import ROOT, Tablet, TestPairing, select_center


def check(serial, address):
    tablet = Tablet(serial, package="dev.ekrankalem.qa")
    fixture = ROOT / "tests/TouchSmoke/bin/Debug/net10.0-windows/TouchSmoke.dll"
    with subprocess.Popen(
        ["dotnet", str(fixture), "--tablet-host", address],
        stdout=subprocess.PIPE,
        text=True,
    ) as host:
        try:
            assert host.stdout is not None
            pairing = TestPairing.parse(host.stdout.readline().strip(), require="EK1")
            tablet.open()
            tablet.enter_pairing_code(pairing)
            tablet.tap("Bağlan")
            tablet.wait_for("Dokunmatiği kapat")
            x, y = map(
                int,
                select_center(
                    tablet.tree(),
                    lambda node: node.get("class") == "android.view.SurfaceView",
                ),
            )
            tablet.device(
                "shell",
                "input",
                "touchscreen",
                "swipe",
                str(x - 30),
                str(y),
                str(x + 32),
                str(y + 12),
                "360",
            )
            if host.wait(timeout=14) != 0:
                raise RuntimeError(
                    "Windows did not receive the tablet's complete touch gesture"
                )
            print(host.stdout.read().strip())
        finally:
            try:
                tablet.stop()
            finally:
                if host.poll() is None:
                    host.terminate()
                    host.wait(timeout=5)


if __name__ == "__main__":
    check(*sys.argv[1:])
