"""Offline PresentMon CSV analysis. Only aggregated metrics are printed."""
import csv
import math
import statistics as st
import sys
from collections import defaultdict
from pathlib import Path


def number(value):
    try:
        n = float(value)
        return n if math.isfinite(n) else None
    except (ValueError, TypeError):
        return None


def summarize(times, min_seconds=55):
    if len(times) < 1000 or sum(times) < min_seconds*1000:
        raise ValueError(f"amostra com menos de {min_seconds} segundos ou 1000 quadros")
    ordered = sorted(times, reverse=True)
    n = math.ceil(len(times) * .01)
    return (1000 / st.mean(times), 1000 / st.mean(ordered[:n]),
            st.mean(times), ordered[n-1], sum(times) / 1000)


def analyze(frames, system):
    streams = defaultdict(list)
    with frames.open(encoding="utf-8-sig", newline="") as f:
        reader = csv.DictReader(f)
        schema = reader.fieldnames or []
        key = next((k for k in ("MsBetweenPresents", "FrameTime") if k in schema), None)
        if not key:
            raise ValueError("coluna de tempo de quadro ausente")
        for row in reader:
            frame = number(row[key])
            if frame is not None and frame > 0:
                streams[(row.get("ProcessID"), row.get("SwapChainAddress"))].append(frame)
    if not streams:
        raise ValueError("sem quadros")
    times = max(streams.values(), key=len)
    fps, low, mean, p99, duration = summarize(times)
    with system.open(encoding="utf-8-sig", newline="") as f:
        samples = list(csv.DictReader(f))
    if not samples or abs(float(samples[-1]["elapsed_s"]) - duration) > max(5, duration*.1):
        raise ValueError("duração do jogo e do monitoramento divergentes")
    def average(field):
        values = [v for r in samples if (v := number(r.get(field))) is not None]
        return st.mean(values) if values else None
    # The sampler stores cumulative CPU time as a share of elapsed wall time.
    return fps, low, mean, p99, duration, number(samples[-1]["cpu_percent"]), average("gpu_busy_engine_percent"), average("private_mib")


def summary(folder):
    data = defaultdict(dict)
    for path in sorted(folder.glob("*.frames.csv")):
        name = path.name.removesuffix(".frames.csv")
        scenario, _, run = name.rpartition("-")
        if scenario not in ("base", "single", "compat3", "gpu3", "discord") or not run.isdigit():
            continue
        data[scenario][run] = analyze(path, folder / (name+".system.csv"))
    if not data.get("base"):
        raise ValueError("falta a referência sem transmissão")
    print("Cenário | n | FPS | 1% low | ms | p99 ms | s | CPU % | GPU % | MiB | queda FPS | queda low")
    def cell(x):
        return "—" if x is None else f"{x:.2f}"
    for label in ("base", "single", "compat3", "gpu3", "discord"):
        pairs = sorted(data["base"].keys() & data[label].keys())
        if not pairs:
            print(label, "| pendente")
            continue
        values = [data[label][r] for r in pairs]
        if any(abs(data["base"][r][4] - data[label][r][4]) > 5 for r in pairs):
            raise ValueError("use a mesma duração em todas as rodadas")
        medians = [st.median(col) if None not in col else None for col in zip(*values)]
        drops = [st.median(100*(1-data[label][r][i]/data["base"][r][i]) for r in pairs) for i in (0, 1)]
        print(" | ".join([label, str(len(pairs)), *map(cell, medians), *map(cell, drops)]))
        if label == "single":
            print("Meta de uma camada", "amostra insuficiente" if len(pairs) < 3 else
                  "atingida" if drops[0] < 5 and drops[1] < 10 else "não atingida")


if __name__ == "__main__":
    summary(Path(sys.argv[1]))
