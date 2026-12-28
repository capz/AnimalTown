"""Compare four cold-start CSV reports per mode, on one machine only."""
import argparse
import csv
import math
from pathlib import Path
from statistics import mean

BUDGETS=(0,128,256,512)
FIELDS=("frame","frame_us","gpu_wait_us","retrace_wait_us","draw_submissions",
        "triangles","texture_bindings","material_changes","presentation")
KEYS=("build","commit","mode","seed","width","height","warm_frames","samples")
NUMERIC=("budget_kib","live_released_bytes","reserved_bytes","offered_bytes",
         "admitted","live_textures","preload_binds","normal_draw_path_binds",
         "denied","benchmark_state_bytes","free_mem1_start","free_mem1_end")

def read(path):
    with open(path,encoding="utf-8-sig",newline="") as src:
        line=src.readline().strip()
        if not line.startswith("# "):raise ValueError(f"{path}: missing metadata")
        meta=dict(field.split("=",1) for field in line[2:].split(","))
        if any(k not in meta for k in KEYS):raise ValueError(f"{path}: incomplete identity")
        for key in NUMERIC:meta[key]=int(meta[key])
        parser=csv.DictReader(src)
        if tuple(parser.fieldnames or ())!=FIELDS:raise ValueError(f"{path}: unexpected columns")
        rows=[{k:int(row[k]) for k in FIELDS} for row in parser]
    if len(rows)!=360 or meta["samples"]!="360" or meta["warm_frames"]!="120":
        raise ValueError(f"{path}: incomplete measurement")
    for i,row in enumerate(rows):
        if row["frame"]!=i or min(row["frame_us"],row["draw_submissions"],row["triangles"])<=0:
            raise ValueError(f"{path}: invalid frame {i}")
        if i and (row["presentation"]-rows[i-1]["presentation"])%2**32!=1:
            raise ValueError(f"{path}: missing presentation")
    budget=meta["budget_kib"]
    if budget not in BUDGETS or not 0<=meta["live_released_bytes"]<=meta["reserved_bytes"]<=budget*1024:
        raise ValueError(f"{path}: invalid residency accounting")
    if budget and not(meta["live_released_bytes"] and meta["preload_binds"]):
        raise ValueError(f"{path}: no observed preload")
    return meta,rows

def percentile(values,p):
    ordered=sorted(values)
    return ordered[max(0,math.ceil(p*len(ordered))-1)]

def compare(reports):
    base=reports[0]
    for budget in BUDGETS:
        meta,rows=reports[budget]
        if any(meta[k]!=base[0][k] for k in KEYS):
            raise ValueError("Mismatched build, scene, seed or display")
        if meta["budget_kib"]!=budget:raise ValueError("Mismatched budget")
        frames=[row["frame_us"] for row in rows]
        draws=[row["draw_submissions"] for row in rows]
        triangles=[row["triangles"] for row in rows]
        matched=all((a["draw_submissions"],a["triangles"],a["texture_bindings"])==
                    (b["draw_submissions"],b["triangles"],b["texture_bindings"])
                    for a,b in zip(rows,base[1]))
        yield (budget,meta["live_released_bytes"],meta["reserved_bytes"],
               meta["free_mem1_start"]-base[0]["free_mem1_start"],
               mean(frames),percentile(frames,.5),percentile(frames,.95),
               percentile(frames,.99),max(frames),
               mean(row["gpu_wait_us"] for row in rows),
               mean(row["retrace_wait_us"] for row in rows),
               mean(draws),mean(triangles),meta["preload_binds"],matched)

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--platform",required=True,choices=("gamecube","dolphin"))
    p.add_argument("reports",type=Path,nargs="+");a=p.parse_args()
    modes={}
    for path in a.reports:
        meta,rows=read(path)
        mode=meta["mode"];budget=meta["budget_kib"]
        if mode not in ("world","texture"):raise ValueError("Unknown mode")
        group=modes.setdefault(mode,{})
        if budget in group:raise ValueError("Duplicate budget; compare one cold-run set at a time")
        group[budget]=(meta,rows)
    print("Platform:",a.platform,"(user supplied; do not combine platforms)")
    for mode,reports in sorted(modes.items()):
        if set(reports)!=set(BUDGETS):raise ValueError(f"{mode}: all four budgets required")
        print("\n"+mode+" | build "+reports[0][0]["build"]+" | "+reports[0][0]["commit"])
        print("budget KiB | retired B | used TMEM B | free MEM1 delta B | mean us | p50 | p95 | p99 | max | GX wait us | VI wait us | draws | triangles | preload binds | matched workload")
        for r in compare(reports):
            print(" | ".join(f"{x:.1f}" if isinstance(x,float) else str(x) for x in r))
        if a.platform=="gamecube":
            for budget in BUDGETS:
                meta=reports[budget][0]
                tx=int(meta.get("tx_window_clocks",0))
                tc=int(meta.get("tc_window_clocks",0))
                if tx>0 and tc>0:
                    stalls=int(meta["tx_stall_clocks"])/tx
                    misses=1e6*int(meta["tc_misses"])/tc
                    print(f"{budget} KiB | GX texture stall clocks {stalls:.2%} | misses per million GX clocks {misses:.2f}")
        print("Interpret timing only where workload matches and the rendered image is visually correct.")

if __name__=="__main__":main()
