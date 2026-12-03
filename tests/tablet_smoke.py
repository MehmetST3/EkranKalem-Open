"""Drive only our test app on an explicitly selected physical Android device."""

import argparse
import os
import re
import socket
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack, contextmanager

from tablet_support import ROOT, Tablet, TestPairing, select_center

HOST = ROOT / "windows" / "StreamHost" / "bin" / "Debug" / "net10.0" / "StreamHost.dll"
PEN_HOST = (
    ROOT / "tests" / "PenSmoke" / "bin" / "Debug" / "net10.0-windows" / "PenSmoke.dll"
)
PEN_PAIRING_TIMEOUT = 12
MAX_PAIRING_LINE = 160


def stop_fixture(host):
    if host.poll() is None:
        host.terminate()
        host.wait(timeout=10)


@contextmanager
def running_pen_fixture(address, *, extended):
    import msvcrt

    with ExitStack() as cleanup:
        read_fd, write_fd = os.pipe()
        channel = cleanup.enter_context(os.fdopen(read_fd, encoding="ascii"))
        child_end = cleanup.enter_context(os.fdopen(write_fd, "wb"))
        writer = msvcrt.get_osfhandle(child_end.fileno())
        command = [
            "dotnet",
            str(PEN_HOST),
            "--tablet-host",
            address,
            "--pairing-pipe",
            str(writer),
        ]
        if extended:
            command.append("--extended")

        reader = cleanup.enter_context(ThreadPoolExecutor(max_workers=1))
        # Only the child inherits the write handle; closing our copy also makes child exit observable.
        os.set_handle_inheritable(writer, True)
        startup = subprocess.STARTUPINFO(lpAttributeList={"handle_list": [writer]})
        host = cleanup.enter_context(
            subprocess.Popen(
                command,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                text=True,
                startupinfo=startup,
                close_fds=True,
            )
        )
        cleanup.callback(stop_fixture, host)
        child_end.close()
        try:
            code = reader.submit(channel.readline, MAX_PAIRING_LINE).result(
                timeout=PEN_PAIRING_TIMEOUT
            )
        except TimeoutError:
            raise RuntimeError(
                "The private pen pairing channel did not respond"
            ) from None
        if not code:
            try:
                _, diagnostics = host.communicate(timeout=2)
            except subprocess.TimeoutExpired:
                raise RuntimeError(
                    "The pen fixture closed its pairing channel without sending a code"
                ) from None
            if "does not own the selected monitor center" in diagnostics:
                raise RuntimeError(
                    "The pen test window did not cover the selected monitor's center"
                )
            raise RuntimeError(
                f"The Windows pen fixture exited before pairing (status {host.returncode})"
            )
        yield host, TestPairing.parse(code.strip(), require="EK1")


@contextmanager
def running_video_fixture(command):
    with subprocess.Popen(command, stdout=subprocess.PIPE, text=True) as host:
        try:
            assert host.stdout is not None
            yield host, TestPairing.parse(host.stdout.readline().strip(), require="EK1")
        finally:
            stop_fixture(host)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("serial")
    parser.add_argument("host")
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--live-desktop", action="store_true")
    source.add_argument("--native-120", action="store_true")
    source.add_argument("--pen-pad", action="store_true")
    parser.add_argument("--extended-pen", action="store_true")
    parser.add_argument(
        "--qa",
        action="store_true",
        help="use the separate deviceQa APK; leave the saved PC alone",
    )
    parser.add_argument("--monitor")
    parser.add_argument("--expected-size")
    parser.add_argument("--latency", action="store_true")
    args = parser.parse_args()
    if args.monitor and not args.live_desktop:
        parser.error("--monitor requires --live-desktop")
    if args.extended_pen and not args.pen_pad:
        parser.error("--extended-pen requires --pen-pad")
    package = "dev.ekrankalem.qa" if args.qa else "dev.ekrankalem"
    tablet = Tablet(args.serial, package=package)

    def logs():
        return tablet.device("logcat", "-d", "-s", "EkranKalem:I", "*:S").splitlines()

    if args.pen_pad:
        fixture = running_pen_fixture(args.host, extended=args.extended_pen)
    else:
        with socket.socket() as reservation:
            reservation.bind((args.host, 0))
            port = reservation.getsockname()[1]
        command = ["dotnet", str(HOST), args.host, str(port)]
        if args.native_120:
            command.append("--test-native-120")
        elif args.monitor:
            command.append(f"--monitor={args.monitor}")
        elif not args.live_desktop:
            command.append("--test-pattern")
        fixture = running_video_fixture(command)
    with ExitStack() as cleanup:
        host, pairing = cleanup.enter_context(fixture)
        cleanup.callback(tablet.stop)
        if pairing.host != args.host:
            raise RuntimeError("The test listener bound an unexpected host")
        try:
            tablet.device(
                "shell",
                "toybox",
                "nc",
                "-z",
                "-w",
                "4",
                pairing.host,
                str(pairing.port),
            )
        except subprocess.CalledProcessError as error:
            raise RuntimeError(
                "Tablet could not open TCP to the test listener over Wi-Fi"
            ) from error
        print("PASS: tablet can reach the Windows listener over LAN", flush=True)
        baseline = set(logs())
        tablet.open()
        tablet.enter_pairing_code(pairing)
        label = "Kalem yüzeyi" if args.pen_pad else "Bağlan"
        tablet.tap(label)

        if args.pen_pad:
            x, y = map(
                int,
                select_center(
                    tablet.tree(),
                    lambda a: a.get("content-desc") == "S Pen çizim alanı",
                ),
            )
            strokes = [
                f"input stylus swipe {x - 22} {y + offset} {x + 22} {y + offset + 10} 350"
                for offset in (0, 16, -16)
            ]
            tablet.device("shell", stdin="\n".join([*strokes, "exit", ""]))
            stdout, stderr = host.communicate(timeout=50)
            if any(
                secret in stdout or secret in stderr
                for secret in (pairing.token, pairing.pin)
            ):
                raise RuntimeError(
                    "Pairing data reached the Windows pen fixture's console output"
                )
            if host.returncode != 0:
                if stderr:
                    print(stderr.strip(), file=sys.stderr)
                raise RuntimeError(
                    "Windows pen fixture did not receive the expected stroke"
                )
            print(stdout.strip())
            return

        deadline = time.monotonic() + 23
        first_frame = None
        pid = tablet.pid()
        while time.monotonic() < deadline:
            if not pid or tablet.pid() != pid:
                raise RuntimeError("Android receiver exited during playback")
            for line in logs():
                if line in baseline:
                    continue
                if "First frame" in line:
                    first_frame = line.split("First frame", 1)[1].strip()
                if "Playback stopped:" in line:
                    raise RuntimeError(line.split("Playback stopped:", 1)[1].strip())
                if "Video sample" in line and first_frame:
                    sample = line.split("Video sample", 1)[1].strip()
                    rendered = re.search(r"(?:rendered|submitted)=(\d+)", sample)
                    assert rendered is not None and int(rendered[1]) > 0
                    if args.expected_size:
                        assert first_frame == args.expected_size, first_frame
                    print(
                        f"PASS: real tablet first frame {first_frame}; {sample}",
                        flush=True,
                    )
                    if args.latency:
                        probe = ROOT / "tests" / "LatencyProbe" / "decode_latency.py"
                        subprocess.run(
                            [
                                sys.executable,
                                str(probe),
                                "--serial",
                                args.serial,
                                "--samples",
                                "10",
                                "--interval",
                                "0.12",
                            ],
                            timeout=30,
                            check=True,
                        )
                    tablet.tap("Bağlantıyı kes")
                    tablet.assert_control("Bağlan", enabled=True)
                    return
            time.sleep(0.5)
        notices = [node.get("text", "") for node in tablet.tree().iter("node")]
        public_status = next(
            (
                item
                for item in notices
                if item.startswith(("PC'ye", "Görüntü", "Bu kod"))
            ),
            None,
        )
        raise RuntimeError(
            f"No decoder sample; first frame: {first_frame or 'none'}; status: {public_status}"
        )


if __name__ == "__main__":
    main()
