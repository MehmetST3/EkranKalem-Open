"""Check authorized WASAPI playback and local freeze/recovery on a physical tablet."""

import argparse
import contextlib
import re
import socket
import struct
import subprocess
import time

from pinned_https import pinned_https
from tablet_support import ROOT, Tablet, TestPairing, select_center
from tablet_ui import check_reachability, running_companion


@contextlib.contextmanager
def live_host(address, port, *, audio):
    binary = ROOT / "windows/StreamHost/bin/Debug/net10.0/StreamHost.dll"
    command = ["dotnet", str(binary), address, str(port), "--test-pattern"]
    if audio:
        command.append("--audio")
    with subprocess.Popen(command, stdout=subprocess.PIPE, text=True) as proc:
        try:
            assert proc.stdout is not None
            code = TestPairing.parse(proc.stdout.readline().strip(), require="EK1")
            yield code
        finally:
            proc.terminate()
            proc.wait(timeout=8)


def play_test_tone(pairing):
    with subprocess.Popen(
        [
            "ffplay",
            "-nodisp",
            "-autoexit",
            "-hide_banner",
            "-loglevel",
            "error",
            "-volume",
            "15",
            "-f",
            "lavfi",
            "-i",
            "sine=frequency=440:duration=1.6",
        ],
        stdout=subprocess.DEVNULL,
    ) as player:
        with pinned_https(pairing.host, pairing.port, pairing.pin, 8) as conn:
            conn.request(
                "GET",
                "/audio.pcm",
                headers={"Authorization": "Bearer " + pairing.token},
            )
            response = conn.getresponse()
            if response.status != 200:
                raise RuntimeError(f"Windows audio unavailable: {response.status}")
            marker, rate = struct.unpack(">4sI", response.read(8))
            assert marker == b"EKA1" and 8000 <= rate <= 96000
            pcm = response.read(rate * 2)
            peak = max(abs(sample) for (sample,) in struct.iter_unpack("<h", pcm))
            assert peak >= 80, f"Live WASAPI stream contains no tone (peak {peak})"
            print(
                f"PASS: live WASAPI captured local playback, {rate} Hz stereo PCM",
                flush=True,
            )
        if player.wait(timeout=8):
            raise RuntimeError("The QA tone did not play cleanly")


def check(tablet, address):
    with socket.socket() as reservation:
        reservation.bind((address, 0))
        port = reservation.getsockname()[1]
    try:
        with live_host(address, port, audio=True) as pairing:
            with pinned_https(address, port, pairing.pin, 5) as conn:
                conn.request("GET", "/audio.pcm")
                assert conn.getresponse().status == 401, (
                    "Unpaired request reached Windows audio"
                )
            play_test_tone(pairing)
            tablet.open()
            tablet.enter_pairing_code(pairing)
            tablet.tap("Bağlan")
            tablet.wait_for("Kareyi dondur", timeout=15)
            check_clear_video_area(tablet)
            tablet.tap("Sesi tablette aç")
            tablet.wait_for("Tablet sesini kapat", timeout=12)
            pid = tablet.pid()
            logs = tablet.device(
                "logcat", "-d", f"--pid={pid}", "-s", "EkranKalem:I", "*:S"
            )
            assert "Tablet audio started" in logs, "Android did not start AudioTrack"
            tablet.tap("Tablet sesini kapat")
            tablet.tap("Kareyi dondur")
            tablet.wait_for("Kareyi kaydet")
            x, y = map(
                int,
                select_center(
                    tablet.tree(),
                    lambda node: node.get("content-desc") == "Dondurulan kareye yaz",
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
                "220",
            )
            gallery = "/sdcard/Pictures/EkranKalem"
            listing = f"ls -1 {gallery} 2>/dev/null || true"
            before = set(tablet.device("shell", listing).splitlines())
            tablet.tap("Kareyi kaydet")
            deadline = time.monotonic() + 7
            while time.monotonic() < deadline:
                new = set(tablet.device("shell", listing).splitlines()) - before
                created = [
                    name
                    for name in new
                    if name.startswith("EkranKalem-Kare-") and name.endswith(".png")
                ]
                if len(created) == 1:
                    break
                time.sleep(0.25)
            else:
                raise RuntimeError(
                    "The annotated frozen frame did not reach Android Gallery"
                )
            name = created[0]
            stamp = name.removeprefix("EkranKalem-Kare-").removesuffix(".png")
            assert stamp.isascii() and stamp.isdigit(), (
                "Unexpected app-owned PNG filename"
            )
            target = f"{gallery}/{name}"
            try:
                header = tablet.device(
                    "shell", "od", "-A", "n", "-t", "x1", "-N", "8", target
                ).split()
                assert header == ["89", "50", "4e", "47", "0d", "0a", "1a", "0a"], (
                    "Gallery file is not PNG"
                )
            finally:
                tablet.device("shell", "rm", "-f", target)
            tablet.tap("Canlıya dön")
            tablet.wait_for("Kareyi dondur")
            print(
                "PASS: real tablet started AudioTrack, annotated a frozen frame, saved a PNG and returned to live",
                flush=True,
            )
        # A new temporary identity cannot be substituted for the pinned live session. Keep
        # certificate/identity stable for the separate reconnect fixture; this check proves it stays in the viewer.
        time.sleep(2)
        tablet.assert_control("Bağlantıyı kes", enabled=True)
        print("PASS: loss of PC video did not dismiss the active viewer", flush=True)
    finally:
        tablet.stop()


def check_clear_video_area(tablet):
    def bounds(node):
        return tuple(map(int, re.findall(r"-?\d+", node["bounds"])))

    nodes = [node.attrib for node in tablet.tree().iter("node")]
    video = next(
        node for node in nodes if node.get("class") == "android.view.SurfaceView"
    )
    left, top, right, bottom = bounds(video)
    for label in ("Bağlantıyı kes", "Sesi tablette aç", "Kareyi dondur"):
        control = next(node for node in nodes if node.get("text") == label)
        x1, y1, x2, y2 = bounds(control)
        assert x2 <= left or x1 >= right or y2 <= top or y1 >= bottom, (
            f"{label} overlaps live video"
        )
    print("PASS: Android controls are outside the live video viewport", flush=True)


def check_reconnect(tablet, exe):
    try:
        with running_companion(exe) as first:
            check_reachability(tablet, first)
            tablet.open()
            tablet.enter_pairing_code(first, reuse_saved_pc=True)
            tablet.tap("Bağlan")
            tablet.wait_for("Kareyi dondur", timeout=15)
            pid = tablet.pid()

        tablet.wait_for("Görüntü yeniden bağlanıyor.", timeout=8)
        tablet.assert_control("Bağlantıyı kes", enabled=True)
        with running_companion(exe) as restarted:
            assert restarted == first, "The Windows pairing changed during restart"
            deadline = time.monotonic() + 16
            while time.monotonic() < deadline:
                logs = tablet.device(
                    "logcat", "-d", f"--pid={pid}", "-s", "EkranKalem:I", "*:S"
                )
                if "Video reconnected" in logs:
                    break
                time.sleep(0.3)
            else:
                raise RuntimeError(
                    "Video did not reconnect to the same Windows identity"
                )
            assert tablet.pid() == pid, (
                "Android restarted instead of recovering the live session"
            )
            tablet.assert_control("Kareyi dondur", enabled=True)
            tablet.tap("Bağlantıyı kes")
        print(
            "PASS: video automatically reconnected after Windows restarted without a tablet restart or a code"
        )
    finally:
        tablet.stop()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("serial")
    parser.add_argument("host")
    parser.add_argument("--reconnect-exe")
    args = parser.parse_args()
    tablet = Tablet(args.serial, package="dev.ekrankalem.qa")
    if args.reconnect_exe:
        check_reconnect(tablet, args.reconnect_exe)
    else:
        check(tablet, args.host)
