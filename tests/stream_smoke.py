"""Verify the real host via TLS, then probe video independently with FFprobe."""

import json
import pathlib
import socket
import ssl
import subprocess
import sys
import tempfile
import time

from pinned_https import pinned_https


ROOT = pathlib.Path(__file__).resolve().parents[1]
HOST = ROOT / "windows" / "StreamHost" / "bin" / "Debug" / "net10.0" / "StreamHost.dll"


def main():
    if not HOST.is_file():
        sys.exit("No stream host build: expected StreamHost.dll")
    with socket.socket() as reservation:
        reservation.bind(("127.0.0.1", 0))
        port = reservation.getsockname()[1]
    process = subprocess.Popen(
        ["dotnet", str(HOST), "127.0.0.1", str(port), "--test-pattern"],
        stdout=subprocess.PIPE,
        text=True,
    )
    try:
        assert process.stdout is not None
        line = process.stdout.readline().strip()
        prefix, code_host, code_port, token, pin = line.split(":")
        assert (prefix, code_host, code_port) == ("EK1", "127.0.0.1", str(port))

        try:
            with pinned_https(code_host, port, "0" * 64, 12):
                raise AssertionError("Wrong pin was accepted")
        except ssl.SSLCertVerificationError:
            pass

        for headers in ({}, {"Authorization": "Bearer " + "0" * 32}):
            with pinned_https(code_host, port, pin, 12) as connection:
                connection.request("GET", "/display.ts", headers=headers)
                assert connection.getresponse().status == 401

        with pinned_https(code_host, port, pin, 12) as connection:
            connection.request(
                "GET", "/display.ts", headers={"Authorization": "Bearer " + token}
            )
            response = connection.getresponse()
            assert response.status == 200
            assert response.headers["Cache-Control"] == "no-store"
            assert response.headers["Content-Type"] == "video/mp2t"
            with pinned_https(code_host, port, pin, 12) as competing:
                competing.request(
                    "GET", "/display.ts", headers={"Authorization": "Bearer " + token}
                )
                assert competing.getresponse().status == 409
            stream = response.read(188 * 512)

        disconnect_deadline = time.monotonic() + 6
        while True:
            with pinned_https(code_host, port, pin, 12) as connection:
                connection.request(
                    "GET", "/display.h264", headers={"Authorization": "Bearer " + token}
                )
                direct = connection.getresponse()
                if direct.status == 200:
                    assert direct.read(10) == b"EKV2\x05\x00\x03\x20\x00\x3c"
                    for _ in range(4):
                        size = int.from_bytes(direct.read(4), "big")
                        assert 0 < size <= 2 * 1024 * 1024, size
                        frame = direct.read(size)
                        assert len(frame) == size
                        assert frame.startswith((b"\x00\x00\x01", b"\x00\x00\x00\x01"))
                    break
                assert (
                    direct.status == 409 and time.monotonic() < disconnect_deadline
                ), direct.status
            time.sleep(0.1)

        with tempfile.TemporaryDirectory() as scratch:
            sample = pathlib.Path(scratch) / "sample.ts"
            sample.write_bytes(stream)
            probe = subprocess.check_output(
                [
                    "ffprobe",
                    "-v",
                    "fatal",
                    "-select_streams",
                    "v:0",
                    "-show_entries",
                    "stream=codec_name,width,height,r_frame_rate",
                    "-of",
                    "json",
                    str(sample),
                ],
                text=True,
                timeout=15,
            )
        video = json.loads(probe)["streams"][0]
        assert video == {
            "codec_name": "h264",
            "width": 1280,
            "height": 800,
            "r_frame_rate": "60/1",
        }, video
        print(
            "PASS: pinned TLS; 401 without pairing; 409 concurrent; MPEG-TS and direct H.264 1280x800 at 60 fps"
        )
    finally:
        process.terminate()
        process.wait(timeout=10)


if __name__ == "__main__":
    main()
