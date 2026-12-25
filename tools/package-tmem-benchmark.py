"""Package a separately compiled benchmark DOL and exact cooked SD assets.

No source or automatic "normal Depot" identity is copied onto the modified
app. The regular Depot archive remains untouched. Each input asset hash is
verified against the verified Depot manifest before it is repackaged.
"""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import struct
from zipfile import ZipFile, ZIP_DEFLATED

SOURCE="Games/AnimalTown/"
TARGET="apps/animaltown-tmem-benchmark/"
CONFIGS=("world 0","world 128","world 256","world 512",
         "texture 0","texture 128","texture 256","texture 512")

def sha(data):
    return hashlib.sha256(data).hexdigest()

def validate_dol(data):
    if len(data)<256:
        raise ValueError("Missing or short GameCube DOL")
    # DOL header: 7 text + 11 data file offsets, corresponding addresses/sizes.
    offset=struct.unpack_from(">18I",data,0)
    address=struct.unpack_from(">18I",data,0x48)
    size=struct.unpack_from(">18I",data,0x90)
    entry=struct.unpack_from(">I",data,0xe0)[0]
    segments=[(o,a,n) for o,a,n in zip(offset,address,size) if n]
    if not segments or any(o<256 or o+n>len(data) for o,a,n in segments):
        raise ValueError("Corrupt DOL section ranges")
    if not any(n and a<=entry<a+n for a,n in zip(address[:7],size[:7])):
        raise ValueError("DOL entry point outside text")

def package(depot,dol,output):
    executable=dol.read_bytes()
    validate_dol(executable)
    if output.resolve() in (depot.resolve(),dol.resolve()):
        raise ValueError("Benchmark package must have a different filename")
    with ZipFile(depot) as source, ZipFile(output,"x",ZIP_DEFLATED,compresslevel=5) as target:
        manifest=json.loads(source.read(SOURCE+"depot-package.json"))
        if manifest["Schema"]!=1 or manifest["Profile"]!="sd-app":
            raise ValueError("Expected the verified normal SD package")
        files=manifest["Files"]
        if not {"default.dol","content.id","runtime.cfg","buildings.bin","item-icons.dndtex",
                "gorditas-bold.dndtex"}<=files.keys():
            raise ValueError("Incomplete source package")
        hashes={}
        for name,digest in sorted(files.items()):
            if PurePosixPath(name).name!=name or "\\" in name or name in (".",".."):
                raise ValueError("Unexpected non-flat runtime payload")
            data=source.read(SOURCE+name)
            if sha(data)!=digest:
                raise ValueError("Source asset hash mismatch: "+name)
            if name=="default.dol":
                if data==executable:
                    raise ValueError("Expected a separate fail-closed benchmark executable")
                data=executable
            target.writestr(TARGET+name,data);hashes[name]=sha(data)
        marker=b"world 0\n"
        target.writestr(TARGET+"tmem-benchmark.cfg",marker)
        hashes["tmem-benchmark.cfg"]=sha(marker)
        details={"schema":1,"profile":"tmem-benchmark","commit":manifest["Commit"],
                 "version":manifest["Version"],"sourceDigest":manifest["SourceDigest"],
                 "runtimeProfile":manifest["RuntimeProfile"],"files":hashes,
                 "configChoices":CONFIGS,"configIsUserEditable":True}
        target.writestr(TARGET+"tmem-benchmark-manifest.json",json.dumps(details,indent=2)+"\n")
        target.writestr("TMEM-BENCHMARK-README.txt",
            "Copy apps/animaltown-tmem-benchmark/ onto your SD card. Launch default.dol through Swiss.\n"
            "Choose exactly one line in tmem-benchmark.cfg and restart from a cold boot for each run:\n"+
            "\n".join(CONFIGS)+"\n\n"
            "world: fixed AnimalTown scene, gameplay/saves/network disabled. texture: fixed real asset grid.\n"
            "Wait for 120 warm frames + 360 measured presentations. CSV is written beside the DOL after timing.\n"
            "Keep the app separate from Games/AnimalTown. Never mix content or DOLs across builds.\n"
            "This is experimental GX code. Visual correctness and physical performance must be checked on hardware.\n")
    with ZipFile(output) as check:
        assert check.testzip() is None
        for name,digest in hashes.items():
            assert sha(check.read(TARGET+name))==digest
        assert check.read(TARGET+"default.dol")==executable
    return details

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("depot",type=Path);p.add_argument("dol",type=Path);p.add_argument("output",type=Path)
    args=p.parse_args()
    print(json.dumps(package(args.depot,args.dol,args.output),indent=2))
