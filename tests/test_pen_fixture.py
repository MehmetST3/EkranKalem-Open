"""Check that the tablet pen fixture requires a private pairing channel."""

import subprocess
import sys
import unittest

from tablet_smoke import PEN_HOST


@unittest.skipUnless(sys.platform == "win32", "PenSmoke uses Windows Ink")
class PenFixtureAdmissionTest(unittest.TestCase):
    def test_missing_or_invalid_pairing_pipe_is_rejected(self):
        for pipe in ([], ["--pairing-pipe", "not-a-handle"]):
            with self.subTest(pipe=pipe):
                process = subprocess.run(
                    ["dotnet", str(PEN_HOST), "--tablet-host", "10.254.254.254", *pipe],
                    capture_output=True,
                    timeout=15,
                    check=False,
                )
                self.assertFalse(
                    b"EK1:" in process.stdout + process.stderr,
                    "The fixture wrote a pairing code to the console",
                )
                self.assertEqual(
                    process.returncode, 2, "Expected the fixture to reject the command"
                )


if __name__ == "__main__":
    unittest.main()
