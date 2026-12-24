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
        run(check, bank, buffered)
    corrupt.write_bytes(b"Invalid source")
    run(*convert, source, direct, reject=True)
    run(*convert, corrupt, direct, "--replace", reject=True)
    run(*pack, root)
    run(*convert, source, root / "mono.atm", "--mono", "--rate", "16000")

    def marked(track, start, end):
        data = track.read_bytes()
        if (data[:4] != b"ATM2" or struct.unpack_from(">I", data, 28)[0] != start
                or struct.unpack_from(">I", data, 16)[0] != end):
            raise AssertionError("Unexpected loop interval")

    # Named, sub-frame markers. The import drops the outro, never the intro.
    labels = root / "labels.txt"
    labels.write_text("0.5\t0.5\tpoint\n0.25\t1.5\tverse\n0.125125\t1.875375\tchorus\n")
    for path, mode in [(direct, "direct"), (buffered, "buffered")]:
        run(*convert, source, path, "--mode", mode, "--loops", labels, "--loop", "chorus", "--replace")
        marked(path, 4004, 60012)
    if direct.stat().st_size != 32 + ((60012 * 4 + 31) & ~31):
        raise AssertionError("Outro retained")
    run(*pack, root)
    run(check, bank, buffered)
    previous = direct.read_bytes()
    for name in [[], ["--loop", "point"], ["--loop", "missing"]]:
        run(*convert, source, direct, "--loops", labels, *name, "--replace", reject=True)
    if direct.read_bytes() != previous:
        raise AssertionError("Invalid loop replaced good output")
    for start in [4005, 60012, 0xffffffff]:
        data = bytearray(previous)
        struct.pack_into(">I", data, 28, start)
        direct.write_bytes(data)
        run(*pack, root, reject=True)

    sidecar = Path(str(source) + ".loops.json")
    sidecar.write_text('{"version":1,"defaultLoop":"intro","loops":'
                       '[{"name":"intro","startSeconds":0.25,"endSeconds":2}]}')
    run(*convert, source, direct, "--rate", "16000", "--mono", "--replace")
    marked(direct, 4000, 32000)
    sidecar.unlink()
    # Build an ADX v3 fixture with an embedded range, without a sidecar.
    adx = root / "embedded.adx"
    run("ffmpeg", "-v", "error", "-i", source, "-c:a", "adpcm_adx", adx)
    raw = adx.read_bytes()
    offset = struct.unpack_from(">H", raw, 2)[0] + 4
    header = bytearray(raw[:20] + bytes(38) + b"(c)CRI")
    struct.pack_into(">H", header, 2, 60)
    struct.pack_into(">HIIIII", header, 22, 1, 1, 4004, 64 + 125 * 36, 60012, 64 + 1876 * 36)
    adx.write_bytes(header + raw[offset:])
    run(*convert, adx, buffered, "--mode", "buffered", "--rate", "16000", "--replace")
    marked(buffered, 2002, 30006)
    run(*pack, root)

    with wave.open(str(source), "wb") as file:
        file.setparams((2, 2, 32000, 0, "NONE", ""))
        file.writeframes(bytes(32000 * 4 * 60))
    run(*convert, source, direct, "--replace", reject=True)
    run(*convert, source, direct, "--replace", "--mode", "direct", reject=True)
    run(*convert, source, direct, "--replace", "--mode", "buffered", reject=True)
    run(*convert, source, direct, "--replace", "--mono")
    run(*pack, root)
    previous_bank = bank.read_bytes()
    # Each file fits on its own. The full direct-play bank must fit as well.
    buffered.write_bytes(direct.read_bytes())
    run(*pack, root, reject=True)
    assert bank.read_bytes() == previous_bank
    run(*convert, source, buffered, "--replace", "--rate", "16000", "--mono")
    run(*pack, root)
    data = bytearray(direct.read_bytes())
    data[64] ^= 1
    direct.write_bytes(data)
    run(*pack, root, reject=True)
    direct.unlink()
    buffered.unlink()
    run(*pack, root)
    if bank.exists():
        raise AssertionError("Stale music in empty build")
