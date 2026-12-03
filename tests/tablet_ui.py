"""Exercise the real tablet's offline notebook and remembered PC pairing."""

import argparse
import contextlib
import pathlib
import re
import subprocess
import sys
import tempfile
import time

from pinned_https import pinned_https
from tablet_support import ROOT, Tablet, TestPairing, is_code_field, select_center


def note_swipe(tablet):
    x, y = map(
        int,
        select_center(
            tablet.tree(), lambda node: node.get("content-desc") == "Not kâğıdı"
        ),
    )
    tablet.device(
        "shell",
        "input",
        "stylus",
        "swipe",
        str(x - 30),
        str(y),
        str(x + 30),
        str(y),
        "240",
    )


def check_notebook(tablet):
    tablet.open()
    tablet.tap("Not defteri")
    tablet.assert_control("Temizle", enabled=False)
    note_swipe(tablet)
    tablet.assert_control("Temizle", enabled=True)
    tablet.tap("Silgiye geç")
    note_swipe(tablet)
    tablet.assert_control("Temizle", enabled=False)
    tablet.tap("Geri al")
    tablet.assert_control("Temizle", enabled=True)
    tablet.tap("Geri")
    tablet.open()
    tablet.tap("Not defteri")
    tablet.wait_for("PNG kaydet")
    tablet.assert_control("PNG kaydet", enabled=True)
    tablet.assert_control("Temizle", enabled=True)
    tablet.tap("Temizle")
    tablet.assert_control("Temizle", enabled=False)
    tablet.tap("Geri")
    print(
        "PASS: notebook works without PC; stylus writes, erases, undoes and survives process restart",
        flush=True,
    )


@contextlib.contextmanager
def running_companion(exe, *, extended=False, usb=False, high_rate=False, quality=None):
    tool = ROOT / "tests/DesktopSmoke/bin/Debug/net10.0-windows/DesktopSmoke.dll"
    with tempfile.TemporaryFile() as stderr:
        process = subprocess.Popen(
            [
                "dotnet",
                str(tool),
                str(exe),
                "--serve-usb"
                if usb
                else "--serve-extended"
                if extended
                else "--serve-120"
                if high_rate
                else "--serve-compact"
                if quality == "compact"
                else "--serve-detail"
                if quality == "detail"
                else "--serve",
            ],
            cwd=ROOT,
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=stderr,
            text=True,
        )
        failed = False
        try:
            assert process.stdout is not None
            yield TestPairing.parse(process.stdout.readline().strip(), require="EK2")
        except Exception:
            failed = True
            raise
        finally:
            if process.poll() is None:
                assert process.stdin is not None
                process.stdin.write("\n")
                process.stdin.flush()
                process.wait(timeout=15)
            if process.returncode or failed:
                stderr.seek(0)
                details = stderr.read().decode(errors="replace").strip()
                if details:
                    print(f"Windows companion diagnostic: {details}", flush=True)
                if process.returncode:
                    raise RuntimeError(
                        f"Windows companion test exited with {process.returncode}"
                    )


def check_reachability(tablet, pairing):
    host, port = pairing.host, pairing.port
    try:
        tablet.device("shell", "toybox", "nc", "-z", "-w", "3", host, str(port))
    except subprocess.CalledProcessError as failure:
        # Probe the same bound endpoint locally to separate the LAN path from the server.
        with pinned_https(host, port, pairing.pin, 6) as connection:
            connection.request(
                "GET",
                "/display.h264",
                headers={"Authorization": "Bearer " + pairing.token},
            )
            response = connection.getresponse()
            header = response.read(10) if response.status == 200 else b""
            raise RuntimeError(
                f"Tablet cannot reach the Windows companion port; local HTTPS status={response.status}, framed={header.startswith(b'EKV2')}"
            ) from failure


def sample_live_delay(tablet, *, extended=False):
    from PIL import ImageGrab
    from LatencyProbe.decode_latency import age_ms, decode_image, get_tick_ms

    directory = ROOT / "tests/LatencyProbe"
    fixture = directory / "bin/Debug/net10.0-windows/LatencyProbe.exe"
    displays = subprocess.check_output([str(fixture), "--list"], text=True, timeout=5)
    outputs = re.findall(
        r"\[(\d+)\] (primary|secondary) left=(-?\d+) top=(-?\d+) width=(\d+) height=(\d+)",
        displays,
    )
    if extended:
        matches = [
            output
            for output in outputs
            if output[1] == "secondary" and output[4:] == ("2560", "1600")
        ]
    else:
        matches = [output for output in outputs if output[1] == "primary"]
    if len(matches) != 1:
        raise RuntimeError("Could not identify an unambiguous Windows test screen")
    index, _, *geometry = matches[0]
    left, top, width, height = map(int, geometry)
    clock = subprocess.Popen(
        [str(fixture), "--screen", index, "--seconds", "40"], stdout=subprocess.DEVNULL
    )
    try:
        deadline = time.monotonic() + 6
        while True:
            with ImageGrab.grab(
                bbox=(left, top, left + width, top + height), all_screens=True
            ) as screen:
                marker = decode_image(screen)
            if marker is not None and age_ms(marker, get_tick_ms()) < 250:
                break
            if clock.poll() is not None or time.monotonic() >= deadline:
                raise RuntimeError(
                    "The chosen Windows output does not show a current probe marker"
                )
            time.sleep(0.1)
        print("PASS: source display contains the current latency marker", flush=True)
        if extended:
            _, _, *primary = next(
                output for output in outputs if output[1] == "primary"
            )
            x, y, w, h = map(int, primary)
            with ImageGrab.grab(bbox=(x, y, x + w, y + h), all_screens=True) as screen:
                assert decode_image(screen) is None, (
                    "Virtual probe is also visible on the physical primary"
                )
            print(
                "PASS: virtual output shows different content from the physical primary",
                flush=True,
            )
        command = [
            sys.executable,
            str(directory / "decode_latency.py"),
            "--serial",
            tablet.serial,
            "--samples",
            "10",
            "--interval",
            "0.12",
            "--min-valid",
            "8",
        ]
        surface = tablet.find(
            lambda node: node.get("class") == "android.view.SurfaceView"
        )
        if surface is not None:
            bounds = re.findall(r"\d+", surface.get("bounds", ""))
            if len(bounds) == 4:
                command.extend(["--bounds", *bounds])
        subprocess.run(command, timeout=25, check=True)
    finally:
        if clock.poll() is None:
            clock.terminate()
            clock.wait(timeout=5)


def check_saved_pc(tablet, exe, *, latency=False, extended=False):
    def view(*, hold_idle=False, measure=False):
        tablet.tap("Bağlan")
        deadline = time.monotonic() + 15
        while tablet.find(lambda node: node.get("text") == "Bağlantıyı kes") is None:
            if time.monotonic() >= deadline:
                raise RuntimeError(
                    "Tablet did not enter the viewer; inspect EkranKalem logcat"
                )
        if hold_idle:
            # An unchanged desktop can stay idle past the Android HTTP read timeout.
            time.sleep(6)
            tablet.assert_control("Bağlantıyı kes", enabled=True)
        if measure:
            if extended:
                pid = tablet.pid()
                playback = tablet.device(
                    "logcat", "-d", f"--pid={pid}", "-s", "EkranKalem:I", "*:S"
                )
                assert "First frame 2560x1600" in playback, (
                    "Tablet did not decode the native virtual mode"
                )
                print(
                    "PASS: tablet decoded native 2560x1600 virtual desktop", flush=True
                )
            sample_live_delay(tablet, extended=extended)
        tablet.tap("Bağlantıyı kes")
        tablet.assert_control("Bağlan", enabled=True)

    with running_companion(exe, extended=extended) as first_code:
        check_reachability(tablet, first_code)
        host = first_code.host
        tablet.open()
        tablet.enter_pairing_code(first_code, reuse_saved_pc=True)
        view(hold_idle=True)

    with running_companion(exe, extended=extended) as restarted_code:
        check_reachability(tablet, restarted_code)
        assert first_code == restarted_code, (
            "Windows pairing changed after restarting the app"
        )
        tablet.open()
        assert (
            tablet.find(lambda node: node.get("text") == f"Kayıtlı PC · {host}")
            is not None
        )
        assert tablet.find(is_code_field) is None
        view(measure=latency)
    print(
        "PASS: idle desktop stayed connected; both apps restarted and reconnected without a code",
        flush=True,
    )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("serial")
    parser.add_argument("--exe", type=pathlib.Path)
    parser.add_argument("--skip-notebook", action="store_true")
    parser.add_argument("--latency", action="store_true")
    parser.add_argument("--extended", action="store_true")
    args = parser.parse_args()
    if (args.latency or args.extended) and not args.exe:
        parser.error("--latency and --extended require --exe")
    tablet = Tablet(args.serial)
    if not args.skip_notebook:
        check_notebook(tablet)
    if args.exe:
        check_saved_pc(
            tablet,
            args.exe.resolve(),
            latency=args.latency or args.extended,
            extended=args.extended,
        )


if __name__ == "__main__":
    main()
