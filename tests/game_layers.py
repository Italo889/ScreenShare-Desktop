"""Foreground game benchmark. No microphone, room, input hooks, video file or GUI."""
import argparse
import csv
import ctypes as c
import hashlib
import json
import os
import re
import subprocess
import threading
import time
import uuid
from collections import defaultdict
from pathlib import Path
from benchmark import number, summarize

ROOT = Path(__file__).resolve().parents[1]
PM = ROOT / ".work/PresentMon-2.6.1-x64.exe"
APP = ROOT / "dist/lab-game/ScreenShare.exe"
USER = c.WinDLL("user32", use_last_error=True)
USER.GetForegroundWindow.restype = c.c_void_p
CREATE = subprocess.CREATE_NO_WINDOW


def owner(hwnd):
    pid = c.c_ulong()
    USER.GetWindowThreadProcessId(c.c_void_p(hwnd), c.byref(pid))
    return pid.value


def foreground(game):
    return (USER.GetForegroundWindow() == game["Handle"]
            and owner(game["Handle"]) == game["Pid"])


def window(pid, hwnd, exe):
    if not hwnd or owner(hwnd) != pid:
        raise RuntimeError("A janela do jogo mudou")
    cls = c.create_unicode_buffer(512)
    if not USER.GetClassNameW(c.c_void_p(hwnd), cls, len(cls)):
        raise RuntimeError("Classe da janela indisponível")
    # The app resolves the actual title from this HWND before starting OBS.
    return dict(Handle=hwnd, Pid=pid, Title="", Class=cls.value, Exe=exe)


def wait_ready(game, limit):
    end = time.monotonic() + limit
    since = None
    while time.monotonic() < end:
        if foreground(game):
            since = since or time.monotonic()
            if time.monotonic() - since >= 5:
                return
        else:
            since = None
        time.sleep(.25)
    raise RuntimeError("Jogo fora de foco. Nenhuma janela será restaurada.")


def read_engine(proc, events):
    for line in proc.stdout:
        if line.startswith(b"EVENT "):
            events.append(json.loads(line[6:]))


def start_engine(game, direct, seconds, events):
    app = APP
    if direct:
        with APP.open("rb") as f:
            digest = hashlib.file_digest(f, "sha256").hexdigest().upper()
        app = APP.parent / ".local" / ("engine-"+digest) / "ScreenShare.Engine.exe"
        with app.open("rb") as f:
            current = hashlib.file_digest(f, "sha256").hexdigest().upper()
        if current != digest:
            raise RuntimeError("Motor diferente do EXE de laboratório")
    req = dict(Mode=3, Target=game, Audio=False, Test=True, RoomId="", Multi=True,
               Compatibility=not direct, DirectLayers=direct)
    env = dict(os.environ, SCREENSHARE_BENCH_SECONDS=str(seconds+30),
               DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(ROOT/".work/bundle"))
    proc = subprocess.Popen([app, "--engine"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL, creationflags=CREATE, env=env, cwd=APP.parent)
    threading.Thread(target=read_engine, args=(proc, events), daemon=True).start()
    proc.stdin.write(json.dumps(req).encode()+b"\n")
    proc.stdin.flush()
    return proc


def verify(events, direct):
    data = [e for e in events if e.get("Fps") is not None]
    frames = [0,0,0]
    interval = 0
    mbits = 0
    for e in data:
        if "NVENC" not in e["Encoder"] or ("GPU ×3" in e["Encoder"]) != direct:
            raise RuntimeError("O codificador mudou")
        match = re.search(r"\[(\d+)/(\d+)/(\d+)\]",e["Detail"])
        if not match or min(map(int,match.groups())) == 0 or e["Fps"] <= 0:
            raise RuntimeError("Camada sem quadros")
        dt = int(match[1])/e["Fps"]
        interval += dt
        mbits += e["Mbps"]*dt
        for i in range(3):
            frames[i] += int(match[i+1])
    if interval <= 0:
        raise RuntimeError("Nenhuma amostra válida")
    return dict(encoder=data[-1]["Encoder"], high=frames[0]/interval, medium=frames[1]/interval,
                lowLayer=frames[2]/interval, mbps=mbits/interval)


def save_interrupted(folder, name, elapsed, events, direct):
    # Keep only completed video intervals before the first focus loss. Never
    # promote an interrupted run to a valid result or persist window metadata.
    partial = dict(valid=False, firstFocusLoss=elapsed)
    video = [e for e in events if e.get("Fps") is not None]
    if len(video) >= 2:
        try:
            partial["video"] = verify(video[:-1], direct)
            partial["intervals"] = len(video)-1
        except RuntimeError:
            partial["video"] = None
    path = folder / (name+".invalid.txt")
    path.write_text(json.dumps(partial, indent=2), encoding="utf8")


def measure(game, seconds, folder, name, engine, events, first, direct):
    path = folder / (name+".frames.csv")
    if path.exists():
        raise FileExistsError(path)
    args = [PM, "--process_id", str(game["Pid"]), "--session_name", "ss-"+uuid.uuid4().hex,
            "--no_track_input", "--no_console_stats", "--timed", str(seconds),
            "--terminate_after_timed", "--output_file", path]
    pm = subprocess.Popen(args, cwd=folder, creationflags=CREATE,
                          stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    problems = set()
    started = time.monotonic()
    while pm.poll() is None:
        if "jogo perdeu foco" not in problems and not foreground(game):
            problems.add("jogo perdeu foco")
            lost = round(time.monotonic()-started, 2)
            completed = events[first:]
            if engine and not engine.stdin.closed:
                engine.stdin.close()
            save_interrupted(folder, name, lost, completed, direct)
            print("Primeira perda de foco (s):", lost, flush=True)
        if engine and engine.poll() is not None:
            problems.add("motor encerrou")
        time.sleep(.2)
    if pm.returncode or not path.exists():
        raise RuntimeError("PresentMon não gerou quadros: "+pm.stderr.read(500).decode(errors="replace"))
    if problems:
        raise RuntimeError(", ".join(problems))
    streams = defaultdict(list)
    with path.open(encoding="utf-8-sig", newline="") as f:
        for r in csv.DictReader(f):
            if int(r["ProcessID"]) != game["Pid"]:
                raise RuntimeError("Outro processo no CSV")
            dt = number(r.get("MsBetweenPresents", r.get("FrameTime")))
            if dt and dt > 0:
                streams[r["SwapChainAddress"]].append(dt)
    frames = max(streams.values(), key=len)
    fps, low, ms, p99, elapsed = summarize(frames, min_seconds=seconds-5)
    if abs(elapsed - seconds) > 4:
        raise RuntimeError("Duração inválida")
    return dict(fps=fps,low=low,ms=ms,p99=p99,elapsed=elapsed,frames=len(frames),
                streams=sorted(map(len,streams.values()),reverse=True))


def run(game, folder, case, seconds, round_no):
    engine = None
    events = []
    name = f"{case}-{round_no}"
    direct = case == "gpu3"
    print("Preparando", name, flush=True)
    try:
        wait_ready(game, 90)
        if case != "base":
            engine = start_engine(game, direct, seconds, events)
            end = time.monotonic()+35
            while sum(e.get('Fps') is not None for e in events) < 8:
                if not foreground(game):
                    raise RuntimeError("jogo perdeu foco durante o aquecimento")
                if engine.poll() is not None or time.monotonic() >= end:
                    raise RuntimeError(events[-1]["Text"] if events else "Motor indisponível")
                time.sleep(.2)
            verify(events, direct)
        else:
            time.sleep(8)
        if not foreground(game):
            raise RuntimeError("Jogo fora de foco")
        first = len(events)
        row = measure(game, seconds, folder, name, engine, events, first, direct)
        if engine:
            verify(events, direct)
            recent = [e for e in events[first:] if e.get("Fps") is not None]
            if len(recent) < seconds*.85:
                raise RuntimeError("Motor sem progresso contínuo")
            row.update(verify(recent, direct))
        (folder/(name+".json")).write_text(json.dumps(row,indent=2), encoding="utf8")
        print(name, {k:round(v,2) if isinstance(v,float) else v for k,v in row.items()}, flush=True)
    finally:
        if engine and engine.poll() is None:
            engine.stdin.close()
            engine.wait(timeout=15)


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("pid",type=int)
    p.add_argument("hwnd",type=int)
    p.add_argument("exe")
    p.add_argument("series",type=int)
    p.add_argument("--seconds",type=int,choices=range(30,301),default=60)
    p.add_argument("--round",type=int,default=1)
    p.add_argument("--cases",nargs="+",choices=["base","compat3","gpu3"],default=["base","compat3","gpu3"])
    args = p.parse_args()
    with PM.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != "809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a":
            raise RuntimeError("Verifique a CLI x64 do PresentMon 2.6.1")
    game = window(args.pid, args.hwnd, args.exe)
    out = ROOT/".work/benchmark"/("game-"+str(args.series))
    out.mkdir(parents=True,exist_ok=True)
    for case in args.cases:
        try:
            run(game, out, case, args.seconds, args.round)
        except RuntimeError as e:
            if "jogo perdeu foco" not in str(e):
                raise
            print(case, "inválido por perda de foco. Série interrompida.", flush=True)
            raise SystemExit(2)
