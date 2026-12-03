# AudioSmoke

`dotnet run --project tests/AudioSmoke` checks the PCM conversion without opening an audio device.

`python tests/tablet_media.py <serial> <PC-LAN-IP>` starts the real StreamHost in audio mode, verifies that an unpaired request is rejected, and captures a quiet local test signal from the default Windows output through WASAPI. It then exercises tablet audio startup and freeze/resume in the isolated `deviceQa` app. The test removes its own gallery output and may clear only the QA app's stored pairing to enter the temporary fixture code. It does not measure speaker acoustics or audio/video sync.
