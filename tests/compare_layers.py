"""Offline paired test. Requires a LayerBench build, no room or window capture."""
import argparse
import ctypes as ct
import json
import os
import re
import statistics as st
import subprocess
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EXE = ROOT / "dist/lab-motion/ScreenShare.exe"
LAB = ROOT / ".work/lab-trio"


def nvidia():
    try:
        api = ct.WinDLL(str(Path(os.environ["SystemRoot"]) / "System32/nvml.dll"))
        handle = ct.c_void_p()
        if api.nvmlInit_v2() or api.nvmlDeviceGetHandleByIndex_v2(0, ct.byref(handle)):
            return None

        def sample():
            util = (ct.c_uint * 2)()
            enc, period = ct.c_uint(), ct.c_uint()
            mem = (ct.c_ulonglong * 3)()
            if (api.nvmlDeviceGetUtilizationRates(handle, ct.byref(util)) or
                    api.nvmlDeviceGetEncoderUtilization(handle, ct.byref(enc), ct.byref(period)) or
                    api.nvmlDeviceGetMemoryInfo(handle, ct.byref(mem))):
                return None
            return util[0], enc.value, mem[2] / 1048576
        return sample
    except (OSError, AttributeError):
        return None


def run(folder, index, mode, direct, gpu):
    label = "gpu" if direct else "compat"
    prefix = folder / f"{index}-{mode}-{label}"
    log = prefix.with_suffix(".log")
    err = prefix.with_suffix(".err")
    env = dict(os.environ, DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(ROOT/".work/bundle"))
    args = [str(EXE), "--test-color", str(mode), "--motion", "--layers", "--gpu-layers" if direct else "--compat"]
    readings = []
    with log.open("xb") as out, err.open("xb") as errors:
        started = time.monotonic()
        p = subprocess.Popen(args, cwd=EXE.parent, stdout=out, stderr=errors, env=env,
                             creationflags=subprocess.CREATE_NO_WINDOW)
        active = None
        while p.poll() is None:
            time.sleep(.35)
            elapsed = time.monotonic() - started
            if elapsed > 45:
                raise TimeoutError(log)
            if active is None and b'"Started":true' in log.read_bytes():
                active = elapsed
            if gpu and active is not None and 2 <= elapsed-active < 9.5:
                point = gpu()
                if point:
                    readings.append(point)
    lines = log.read_text(encoding="utf-8-sig", errors="replace").splitlines()
    events = [json.loads(s[6:]) for s in lines if s.startswith("EVENT ")]
    samples = [json.loads(s[7:]) for s in lines if s.startswith("SAMPLE ")]
    debug = err.read_text(encoding="utf-8", errors="replace")
    if p.returncode or not events or not events[-1]["Done"] or len(samples)<6:
        raise RuntimeError(f"invalid run {log.name}, rc={p.returncode}, samples={len(samples)}: "+debug[-350:])
    result = samples[-1].copy()
    expected = 1080 if mode>=2 else 720
    if direct:
        ids = re.findall(r"raw=0 H264 decoded \d+x(\d+)",debug)
        if sorted(map(int,ids)) != [expected//3,expected*2//3,expected] or "GPU ×3" not in result["encoder"]:
            raise RuntimeError("Direct GPU path not proven")
    elif "GPU ×3" in result["encoder"] or debug.count(" H264 ")<3:
        raise RuntimeError("Unexpected compatibility backend")
    if min(result["high"],result["medium"],result["low"])<=0:
        raise RuntimeError("Missing layer")
    result.update(mode=mode,run=index,path=label,privateMiB=st.mean(s["privateMiB"] for s in samples),
                  workingMiB=st.mean(s["workingMiB"] for s in samples),startup=active,
                  cpuPct=result["cpuMs"]/(10*result["cores"]))
    if readings:
        for name, values in zip(("gpuPct","encPct","vramMiB"), zip(*readings)):
            result[name]=st.mean(values)
    result["timeline"]=[e["Detail"] for e in events if e["Fps"] is not None]
    result["skipped"]=next((e["Metrics"]["Encode"] for e in reversed(events) if e["Metrics"]),"")
    prefix.with_suffix(".json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf8")
    print(prefix.name, {k:round(v,2) for k,v in result.items() if isinstance(v,float)},result["skipped"],flush=True)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("series",type=int)
    parser.add_argument("--modes",nargs="+",type=int,choices=range(4),default=[3])
    parser.add_argument("--rounds",type=int,choices=range(1,7),default=3)
    args=parser.parse_args()
    folder=LAB/str(args.series)
    folder.mkdir(exist_ok=False,parents=True)
    gpu=nvidia()
    for mode in args.modes:
        for i in range(1,args.rounds+1):
            for direct in ((True,False) if i%2 else (False,True)):
                run(folder,i,mode,direct,gpu)
