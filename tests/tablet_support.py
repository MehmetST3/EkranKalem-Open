"""ADB and UI primitives shared by the real-tablet smoke tests."""

import pathlib
import ipaddress
import re
import shlex
import subprocess
import time
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field


ROOT = pathlib.Path(__file__).resolve().parents[1]


@dataclass(frozen=True)
class TestPairing:
    version: str
    host: str
    port: int
    token: str = field(repr=False)
    pin: str = field(repr=False)

    @classmethod
    def parse(cls, code, *, require=None):
        match = re.fullmatch(
            r"(EK[12]):([0-9.]{7,15}):([1-9]\d{0,4}):([0-9a-f]{32}):([0-9a-f]{64})",
            code,
            re.ASCII,
        )
        if not match:
            raise ValueError("The test listener did not provide a valid pairing code")
        version, host, port, token, pin = match.groups()
        address = ipaddress.IPv4Address(host)
        local = ("127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16")
        if (
            not any(address in ipaddress.IPv4Network(subnet) for subnet in local)
            or int(port) > 65535
        ):
            raise ValueError("The test listener did not provide a valid local endpoint")
        if require and version != require:
            raise ValueError(f"The test listener must provide {require} pairing")
        return cls(version, host, int(port), token, pin)

    def encoded(self):
        return f"{self.version}:{self.host}:{self.port}:{self.token}:{self.pin}"


def select_center(tree, predicate):
    item = next(node for node in tree.iter("node") if predicate(node.attrib))
    left, top, right, bottom = map(int, re.findall(r"-?\d+", item.attrib["bounds"]))
    return str((left + right) // 2), str((top + bottom) // 2)


def is_code_field(node):
    return node.get("class") == "android.widget.EditText"


class Tablet:
    def __init__(self, serial, *, package="dev.ekrankalem"):
        self.serial = serial
        self.package = package
        self.adb = ["adb", "-s", serial]

    def device(self, *arguments, stdin=None):
        return subprocess.check_output(
            self.adb + list(arguments),
            input=stdin,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=18,
        )

    def open(self):
        activity = f"{self.package}/dev.ekrankalem.MainActivity"
        self.device("shell", "am", "start", "-S", "-W", "-n", activity)

    def stop(self):
        self.device("shell", "am", "force-stop", self.package)

    def pid(self):
        process = subprocess.run(
            self.adb + ["shell", "pidof", self.package],
            capture_output=True,
            text=True,
            timeout=8,
        )
        return process.stdout.strip() if process.returncode == 0 else ""

    def tree(self):
        dump = "/data/local/tmp/ekrankalem-ui.xml"
        try:
            self.device("shell", "uiautomator", "dump", dump)
            return ET.fromstring(self.device("shell", "cat", dump))
        finally:
            self.device("shell", "rm", "-f", dump)

    def tap(self, label):
        coords = select_center(self.tree(), lambda node: node.get("text") == label)
        self.device("shell", "input", "tap", *coords)

    def wait_for_node(self, predicate, description, timeout=15):
        deadline = time.monotonic() + timeout
        while True:
            tree = self.tree()
            result = next(
                (node.attrib for node in tree.iter("node") if predicate(node.attrib)),
                None,
            )
            if result is not None:
                return tree, result
            if time.monotonic() >= deadline:
                raise RuntimeError(f"Tablet did not show {description!r}")

    def wait_for(self, label, timeout=15):
        _, result = self.wait_for_node(
            lambda node: node.get("text") == label, label, timeout
        )
        return result

    def find(self, predicate):
        return next(
            (
                node.attrib
                for node in self.tree().iter("node")
                if predicate(node.attrib)
            ),
            None,
        )

    def enter_pairing_code(self, pairing: TestPairing, *, reuse_saved_pc=False):
        code = pairing.encoded()
        tree = self.tree()
        if not any(is_code_field(node.attrib) for node in tree.iter("node")):
            if reuse_saved_pc and any(
                node.get("text") == f"Kayıtlı PC · {pairing.host}"
                for node in tree.iter("node")
            ):
                return
            if self.package != "dev.ekrankalem.qa" or pairing.version != "EK1":
                raise RuntimeError(
                    "Expected an unpaired tablet; its stored PC was not changed"
                )
            self.tap("PC’yi unut")
            confirm = lambda node: (
                node.get("resource-id") == "android:id/button1"
                and node.get("text", "").casefold() == "unut"
            )
            dialog, _ = self.wait_for_node(confirm, "Forget PC confirmation")
            self.device("shell", "input", "tap", *select_center(dialog, confirm))
            tree, _ = self.wait_for_node(is_code_field, "QA pairing field")
        self.device("shell", "input", "tap", *select_center(tree, is_code_field))
        # The pairing credential goes through stdin, not the host's process arguments.
        self.device(
            "shell",
            stdin=f"input text {shlex.quote(code)}\nexit\n",
        )
        # With a hardware keyboard, BACK closes the activity instead of an on-screen IME.
        input_method = self.device("shell", "dumpsys", "input_method")
        if re.search(r"\bmInputShown=true\b", input_method):
            self.device("shell", "input", "keyevent", "BACK")
        current = self.find(is_code_field)
        if current is None:
            raise RuntimeError("Pairing field disappeared during code entry")
        entered = current.get("text", "")
        if entered != code:
            raise RuntimeError(
                f"Pairing field length {len(entered)} did not match the expected {len(code)} characters"
            )

    def assert_control(self, label, *, enabled):
        control = self.find(lambda node: node.get("text") == label)
        assert control and control.get("enabled") == str(enabled).lower(), label
