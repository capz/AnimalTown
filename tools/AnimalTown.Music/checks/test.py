"""Run from the repo root after tools/resolve-packages.ps1. Requires FFmpeg."""
from pathlib import Path
import math
import struct
import subprocess
import tempfile
import wave


def run(*args, reject=False):
    result = subprocess.run(args)
    if (result.returncode != 0) != reject:
        raise RuntimeError(f"Unexpected exit {result.returncode} from {args}")


cli = Path("tools/AnimalTown.Music")
sdk = Path("out/sdk-native")
for project in [cli, "tools/AnimalTown.Tools"]:
    run("dotnet", "build", project, "-c", "Release", "--nologo")

convert = ["dotnet", cli / "bin/Release/net8.0/AnimalTown.Music.dll"]
pack = ["dotnet", "tools/AnimalTown.Tools/bin/Release/net8.0/AnimalTown.Tools.dll", "music"]
with tempfile.TemporaryDirectory() as temp:
    root = Path(temp)
    check = root / "check"
    run("cc", "-std=c11", "-O2", "-Wall", "-Wextra", "-Werror", "-I" + str(sdk / "include"),
        "-ffunction-sections", "-fdata-sections", cli / "checks/decode.c", sdk / "source/audio.c",
        "-Wl,--gc-sections", "-lm", "-o", check)
    source = root / "test fixture.wav"
    direct = root / "assets/music/a.atm"
    buffered = direct.with_name("b.atm")
    bank = root / "out/disc/town-music.bin"
    corrupt = root / "damaged.bin"
    # Small, just over one page, uneven tail, many pages.
    for frames in [1024, 3591, 7167, 72107]:
        with wave.open(str(source), "wb") as file:
            file.setparams((2, 2, 32000, 0, "NONE", ""))
            file.writeframes(b"".join(struct.pack("<hh", int(18000 * math.sin(i * 0.1)),
                                                  int(12000 * math.cos(i * 0.06))) for i in range(frames)))
        run(*convert, source, buffered, "--mode", "buffered", "--replace")
        run(*convert, source, direct, "--replace")
        run(*pack, root)
        run(check, bank)
    corrupt.write_bytes(b"Invalid source")
    run(*convert, source, direct, reject=True)
    run(*convert, corrupt, direct, "--replace", reject=True)
    run(*pack, root)
    run(*convert, source, root / "mono.atm", "--mono", "--rate", "16000")
    with wave.open(str(source), "wb") as file:
        file.setparams((2, 2, 32000, 0, "NONE", ""))
        file.writeframes(bytes(32000 * 4 * 60))
    run(*convert, source, direct, "--replace")
    if direct.read_bytes()[4:8] != struct.pack(">I", 2):
        raise AssertionError("Expected automatic ADPCM selection for one minute at 32 kHz")
    run(*convert, source, direct, "--replace", "--mode", "direct", reject=True)
    data = bytearray(direct.read_bytes())
    data[64] ^= 1
    direct.write_bytes(data)
    run(*pack, root, reject=True)
    direct.unlink()
    buffered.unlink()
    run(*pack, root)
    if bank.exists():
        raise AssertionError("Stale music in empty build")
