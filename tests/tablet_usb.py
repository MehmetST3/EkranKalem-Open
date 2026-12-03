"""Receive pinned video over USB ADB without changing Wi-Fi or the main app."""

import argparse
import pathlib

from tablet_support import Tablet
from tablet_ui import running_companion


def check(tablet, exe):
    with running_companion(exe, usb=True) as pairing:
        endpoint = f"tcp:{pairing.port}"
        if endpoint in tablet.device("reverse", "--list").split():
            raise RuntimeError(
                "The tablet already has a mapping on the EkranKalem port"
            )

        tablet.open()
        tablet.enter_pairing_code(pairing, reuse_saved_pc=True)
        if tablet.find(lambda node: node.get("text") == "USB ile bağlan") is None:
            tablet.tap("Bağlan")
            tablet.wait_for("Bağlantıyı kes")
            tablet.tap("Bağlantıyı kes")

        tablet.device("reverse", "--no-rebind", endpoint, endpoint)
        try:
            tablet.open()
            tablet.wait_for("USB ile bağlan")
            tablet.tap("USB ile bağlan")
            tablet.wait_for("Bağlantıyı kes")
            tablet.assert_control("Kareyi dondur", enabled=True)
            tablet.tap("Bağlantıyı kes")
            assert (
                tablet.find(
                    lambda node: node.get("text") == f"Kayıtlı PC · {pairing.host}"
                )
                is not None
            )
            print(
                "PASS: real tablet received a first frame through USB loopback and retained its LAN identity"
            )
        finally:
            tablet.device("reverse", "--remove", endpoint)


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
