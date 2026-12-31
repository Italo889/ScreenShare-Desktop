"""Summarize the isolated WebRTC uplink test. The receiver is not an SFU."""
import bisect
import json
import math
import re
import sys
from pathlib import Path


def read(path):
    series = {key: [] for key in ("WIRE", "a", "b", "c")}
    edges = []
    for line in path.read_text(errors="replace").splitlines():
        fields = line.split()
        if line.startswith("EDGE "):
            edges.append((fields[2], int(fields[1])/1000))
        if line.startswith("WIRE "):
            # timestamp, bytes sent with IPv4+UDP, offered packets, drops, peak queue, send errors
            series["WIRE"].append((int(fields[1])/1000, *map(int, fields[2:])))
        match = re.fullmatch(r"RID ([abc]) \d+x\d+ frames=(\d+) bytes=(\d+) key=(\d+) t=(\d+)", line)
        if match:
            rid, frames, size, keys, elapsed = match.groups()
            series[rid].append((int(elapsed)/1000, int(size), int(frames), int(keys)))
    if [e[0] for e in edges] != ["cap", "open"] or not all(series.values()):
        raise ValueError("missing limiter transitions or layers")
    for data in series.values():
        if any(b[0] <= a[0] or b[1] < a[1] for a, b in zip(data, data[1:])):
            raise ValueError("non-monotonic counters")
    if series["WIRE"][-1][-1] or not series["WIRE"][-1][1]:
        raise ValueError("UDP route failed")
    return series, edges[0][1], edges[1][1]


def value(data, t, col):
    # Counters are sampled every ~250 ms. Interpolate onto common second boundaries.
    pos = bisect.bisect_left(data, (t,))
    if pos < len(data) and t == data[pos][0]:
        return data[pos][col]
    if not 0 < pos < len(data):
        raise ValueError("outside the recorded interval")
    a, b = data[pos-1], data[pos]
    return a[col]+(b[col]-a[col])*(t-a[0])/(b[0]-a[0])


def gap(data, start, end):
    longest = 0
    prev = None
    for t, _, frames, *_ in data:
        if t < start or t > end:
            continue
        if prev is None or prev[1] != frames:
            prev = t, frames
        longest = max(longest, t-prev[0])
    return longest


def analyze(path):
    data, cap, release = read(path)
    end = min(v[-1][0] for v in data.values())-1
    if cap < 12 or release-cap < 10 or end-release < 12:
        raise ValueError("not enough data")
    events = [json.loads(line[6:]) for line in path.with_suffix(".log").read_bytes().splitlines()
              if line.startswith(b"EVENT ")]
    if not events or not events[-1]["Done"] or "GPU ×3" not in (events[-1]["Encoder"] or ""):
        raise ValueError("direct GPU test incomplete")

    def rate(keys, a, b, col=1):
        return sum(value(data[k], b, col)-value(data[k], a, col) for k in keys)/(b-a)*(8e-6 if col == 1 else 1)

    def interval(a, b):
        return dict(wire=rate(["WIRE"], a, b), video=rate("abc", a, b),
                    high=rate("a", a, b), fps=[rate(k, a, b, 2) for k in "abc"],
                    stalled=[gap(data[k], a, b) for k in "abc"])

    def recovery(keys, target):
        # Report the START of a qualifying sequence. Confirmation takes 3 more seconds.
        for offset in range(math.floor(end-release)-2):
            t = release+offset
            if all(rate(keys, t+i, t+i+1) >= target for i in range(3)):
                return offset
        return None

    before = interval(cap-10, cap)
    wire = data["WIRE"]
    return dict(before=before, limited=interval(cap, release), steady=interval(cap+5, release),
                post=interval(end-10, end), seconds=release-cap, drops=wire[-1][3], packets=wire[-1][2],
                maxQueueBytes=max(v[4] for v in wire), videoRecovery=recovery("abc", before["video"]*.9),
                highRecovery=recovery("a", before["high"]*.9), fullRecovery=recovery("abc", 14.7*.9))


if __name__ == "__main__":
    for arg in sys.argv[1:]:
        print(arg, json.dumps(analyze(Path(arg)), indent=2))
