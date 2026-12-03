"""Fail the pen socket four times while the real tablet stays in a single video session."""

import queue
import subprocess
import sys
import threading
import time

from tablet_support import ROOT, Tablet, TestPairing, select_center


def check(serial, address):
    tablet = Tablet(serial, package="dev.ekrankalem.qa")
    run = ROOT / "tests/PenContinuity/bin/Debug/net10.0/PenContinuity.dll"
    messages = queue.Queue()
    with subprocess.Popen(
        ["dotnet", str(run), address], stdout=subprocess.PIPE, text=True
    ) as fixture:
        stdout = fixture.stdout
        assert stdout is not None

        def read_messages():
            for line in stdout:
                messages.put(line.strip())

        threading.Thread(target=read_messages, daemon=True).start()
        try:
            pairing = TestPairing.parse(messages.get(timeout=9), require="EK1")
            tablet.open()
            tablet.enter_pairing_code(pairing)
            tablet.tap("Bağlan")

            deadline = time.monotonic() + 18
            while True:
                tree = tablet.tree()
                labels = [node.get("text", "") for node in tree.iter("node")]
                assert not any(
                    text.startswith(("S Pen yeniden", "S Pen kullanılamıyor"))
                    for text in labels
                ), "A pen-only interruption appeared over the live video"
                if "Bağlantıyı kes" in labels and not messages.empty():
                    assert messages.get_nowait() == "PEN READY"
                    break
                assert time.monotonic() < deadline, (
                    "Pen did not silently reconnect with video still open"
                )

            x, y = map(
                int,
                select_center(
                    tree, lambda node: node.get("class") == "android.view.SurfaceView"
                ),
            )
            tablet.device(
                "shell",
                "input",
                "stylus",
                "swipe",
                str(x - 20),
                str(y),
                str(x + 20),
                str(y + 10),
                "260",
            )
            assert messages.get(timeout=5) == "PEN INPUT video_requests=1"
            tablet.assert_control("Bağlantıyı kes", enabled=True)
            print(
                "PASS: four pen drops recovered silently; new stroke arrived without restarting video"
            )
        finally:
            tablet.stop()
            fixture.terminate()
            fixture.wait(timeout=6)


if __name__ == "__main__":
    check(*sys.argv[1:])
