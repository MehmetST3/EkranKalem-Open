"""Check the percentile printed by the latency probe with known capture times."""

import io
import sys
import unittest
from contextlib import redirect_stdout
from unittest.mock import patch

import decode_latency as probe


class LatencySummaryTests(unittest.TestCase):
    def test_p90_of_eight_samples_is_the_eighth(self):
        with io.BytesIO() as png:
            probe.synth_strip(100, 480, 100).save(png, "PNG")
            captured = png.getvalue()

        # The visible marker is 1000 ms. Capture times are independent of its age.
        samples = [
            (130, 190),
            (100, 160),
            (120, 180),
            (110, 170),
            (105, 160),
            (125, 180),
            (115, 170),
            (180, 260),
        ]
        captures = [(captured, 1000 + age - rtt, 1000 + age) for rtt, age in samples]
        command = ["probe", "--serial", "fixture", "--samples", "8", "--interval", "0"]
        stdout = io.StringIO()
        with (
            patch.object(probe, "screencap_png", side_effect=captures),
            patch.object(sys, "argv", command),
            redirect_stdout(stdout),
        ):
            self.assertEqual(probe.main(), 0)

        self.assertRegex(stdout.getvalue(), r"# rtt_ms median=\d+ p90=180\b")
        self.assertRegex(stdout.getvalue(), r"# display-age_ms median=\d+ p90=260\b")
