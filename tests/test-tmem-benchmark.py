import importlib.util
import tempfile
from pathlib import Path
import struct
import unittest
import json
from zipfile import ZipFile

ROOT=Path(__file__).resolve().parents[1]
def module(name,file):
    spec=importlib.util.spec_from_file_location(name,ROOT/"tools"/file)
    obj=importlib.util.module_from_spec(spec);spec.loader.exec_module(obj);return obj
compare=module("compare","compare-tmem-benchmarks.py")
package=module("package_bench","package-tmem-benchmark.py")

def dol(byte):
    data=bytearray(260)
    for at,value in ((0,256),(0x48,0x80003100),(0x90,4),(0xe0,0x80003100)):
        struct.pack_into(">I",data,at,value)
    data[-1]=byte
    return bytes(data)

class Tests(unittest.TestCase):
    def test_layout_report(self):
        with tempfile.TemporaryDirectory() as tmp:
            reports={}
            for budget in compare.BUDGETS:
                path=Path(tmp)/str(budget)
                retired=8192 if budget else 0
                meta=dict(build="test",commit="sha",mode="texture",seed=7319,width=640,height=480,
                          warm_frames=120,samples=360,budget_kib=budget,live_released_bytes=retired,
                          reserved_bytes=retired,offered_bytes=8192,admitted=int(bool(budget)),
                          live_textures=int(bool(budget)),preload_binds=360 if budget else 0,
                          normal_draw_path_binds=360,denied=0,benchmark_state_bytes=1024,
                          free_mem1_start=100000+retired,free_mem1_end=100000+retired)
                path.write_text("# "+",".join(f"{k}={v}" for k,v in meta.items())+"\n"+
                                ",".join(compare.FIELDS)+"\n"+
                                "".join(f"{i},33333,100,200,40,80,40,40,{i+1000}\n" for i in range(360)))
                reports[budget]=compare.read(path)
            rows=list(compare.compare(reports))
            self.assertEqual(len(rows),4);self.assertEqual(rows[1][3],8192);self.assertTrue(rows[1][-1])
            path.write_text(path.read_text().replace("359,33333","358,33333"))
            with self.assertRaises(ValueError):compare.read(path)
    def test_packaging(self):
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp);src=root/"depot.zip";native=root/"Game.dol";target=root/"bench.zip"
            native.write_bytes(dol(2))
            payload={name:b"asset" for name in ("content.id","runtime.cfg","buildings.bin","item-icons.dndtex","gorditas-bold.dndtex")}
            payload["default.dol"]=dol(1)
            manifest=dict(Schema=1,Profile="sd-app",Commit="sha",Version="test",SourceDigest="abc",
                          RuntimeProfile=4,Files={n:package.sha(b) for n,b in payload.items()})
            with ZipFile(src,"w") as archive:
                for n,b in payload.items():archive.writestr(package.SOURCE+n,b)
                archive.writestr(package.SOURCE+"depot-package.json",json.dumps(manifest))
            package.package(src,native,target)
            with ZipFile(target) as archive:
                self.assertEqual(archive.read(package.TARGET+"default.dol"),dol(2))
                self.assertEqual(archive.read(package.TARGET+"tmem-benchmark.cfg"),b"world 0\n")
            with self.assertRaises(ValueError):package.validate_dol(b"x")
if __name__=="__main__":unittest.main()
