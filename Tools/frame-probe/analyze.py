#!/usr/bin/env python3
"""Reads what ClearFrameTimeProbe wrote (windows.jsonl, columns.txt, frames.bin) and prints a table
per case and mode: one row a tier, the columns' percentiles over that tier's windows.

    analyze.py <run folder> [--columns dt,main,gpu] [--kind steady] [--csv out.csv] [--against <other run folder>]

Times are milliseconds (the profiler's markers are stored in nanoseconds and shown in ms). "busy" is
the main thread's own work in a frame: the sum of the player loop's phases a play spends time in,
without the wait for the display that "main" and "dt" include where presenting follows the display. A
repetition's percentiles are taken on its own frames and the row shows their median across
repetitions, with the spread (min..max) of the p50. Spoiled windows (the play stopped) are left out."""
import argparse, array, json, os, statistics, sys

NS = 1e-6
COUNTERS = {"GC Allocated In Frame", "GC Allocation In Frame Count", "Batches Count", "SetPass Calls Count",
            "Draw Calls Count", "Vertices Count", "Triangles Count"}
# A frame later than these counts as over budget: one and a half frames and two frames of a 120 Hz display. (Where
# presenting follows the display, half of all frames are a hair over 8.33 ms; that is the display's own jitter.)
BUDGETS = (12.5, 16.667)
TIMINGS = {"dt", "cpu", "main", "render", "gpu", "presentWait", "busy"}
# What the main thread does in a frame, without its wait for the display: the phases that take time in a play.
BUSY = ["Update.ScriptRunBehaviourUpdate", "PreLateUpdate.ScriptRunBehaviourLateUpdate", "PostLateUpdate.PlayerUpdateCanvases",
        "PostLateUpdate.FinishFrameRendering", "PostLateUpdate.PlayerEmitCanvasGeometry", "EarlyUpdate.UpdateCanvasRectTransform"]


def load(folder):
    columns = open(os.path.join(folder, "columns.txt")).read().split("\n")
    columns = [c for c in columns if c]
    windows = [json.loads(line) for line in open(os.path.join(folder, "windows.jsonl")) if line.strip()]
    with open(os.path.join(folder, "frames.bin"), "rb") as raw:
        for window in windows:
            raw.seek(window["offset"])
            window["data"] = {}
            for column in columns:
                values = array.array("f")
                values.frombytes(raw.read(4 * window["frames"]))
                window["data"][column] = values
            if all(name in window["data"] for name in BUSY):
                window["data"]["busy"] = array.array("f", (sum(parts) * NS for parts in zip(*(window["data"][name] for name in BUSY))))
    if windows and "busy" in windows[0]["data"]:
        columns = columns + ["busy"]
    return columns, windows


def scale(column):
    return 1 if column in TIMINGS or column in COUNTERS else NS


def percentile(ordered, p):
    if not ordered:
        return float("nan")
    k = (len(ordered) - 1) * p
    low = int(k)
    high = min(low + 1, len(ordered) - 1)
    return ordered[low] + (ordered[high] - ordered[low]) * (k - low)


def stats(values, factor):
    ordered = sorted(v * factor for v in values if v == v)
    if not ordered:
        return None
    return {"n": len(ordered), "mean": sum(ordered) / len(ordered), "p50": percentile(ordered, 0.5),
            "p95": percentile(ordered, 0.95), "p99": percentile(ordered, 0.99), "max": ordered[-1]}


def tier_key(name):
    return float("inf") if name == "full" else float(name)


def summarize(windows, columns, kind):
    """{(case, mode): {tier: {column: {stat: [per-rep values]}, 'meta': window}}}"""
    table = {}
    for window in windows:
        if window["kind"] != kind or window.get("spoiled"):
            continue
        row = table.setdefault((window["case"], window["mode"]), {}).setdefault(window["tier"], {"meta": window, "reps": 0, "over": {}})
        row["reps"] += 1
        for column in columns:
            s = stats(window["data"][column], scale(column))
            if s is None:
                continue
            cell = row.setdefault(column, {})
            for name, value in s.items():
                cell.setdefault(name, []).append(value)
        for budget in BUDGETS:
            over = sum(1 for v in window["data"]["dt"] if v > budget)
            row["over"].setdefault(budget, []).append((over, window["frames"]))
    return table


def med(values):
    return statistics.median(values) if values else float("nan")


def show(table, columns, picked, against=None, shown=("p50", "p95", "p99", "max")):
    for (case, mode) in sorted(table):
        tiers = sorted(table[(case, mode)], key=tier_key)
        print(f"\n## {case} / {mode}")
        head = ["tier", "reps", "dancers", "layers", "runs", "verts"]
        for column in picked:
            head += [f"{column} {shown[0]}"] + list(shown[1:])
            if against:
                head += ["Δp50", "Δp95"]
        head += [f">{budget:.2f}ms" for budget in BUDGETS]
        print("| " + " | ".join(head) + " |")
        print("|" + "---|" * len(head))
        for tier in tiers:
            row = table[(case, mode)][tier]
            meta = row["meta"]
            cells = [tier, str(row["reps"]), str(meta["dancers"]), str(meta["layers"]), str(meta["runs"]), str(meta["vertices"])]
            other = against.get((case, mode), {}).get(tier) if against else None
            for column in picked:
                cell = row.get(column)
                if not cell:
                    cells += ["-"] * (len(shown) + (2 if against else 0))
                    continue
                digits = 0 if column in COUNTERS else 3
                p50 = med(cell["p50"])
                spread = f" ({min(cell['p50']):.{digits}f}..{max(cell['p50']):.{digits}f})" if len(cell["p50"]) > 1 else ""
                for name in shown:
                    if name == "p50":
                        cells.append(f"{p50:.{digits}f}{spread}")
                    elif name == "max":
                        cells.append(f"{max(cell['max']):.{digits}f}")
                    else:
                        cells.append(f"{med(cell[name]):.{digits}f}")
                if against:
                    if other and other.get(column):
                        cells += [f"{p50 - med(other[column]['p50']):+.{digits}f}", f"{med(cell['p95']) - med(other[column]['p95']):+.{digits}f}"]
                    else:
                        cells += ["-", "-"]
            for budget in BUDGETS:
                over = sum(o for o, _ in row["over"][budget])
                frames = sum(f for _, f in row["over"][budget])
                cells.append(f"{over}/{frames}")
            print("| " + " | ".join(cells) + " |")


def write_csv(path, table, columns):
    with open(path, "w") as out:
        out.write("case,mode,tier,reps,dancers,layers,runs,vertices,triangles,column,n,mean,p50,p50_min,p50_max,p95,p99,max\n")
        for (case, mode) in sorted(table):
            for tier in sorted(table[(case, mode)], key=tier_key):
                row = table[(case, mode)][tier]
                meta = row["meta"]
                for column in columns:
                    cell = row.get(column)
                    if not cell:
                        continue
                    out.write(",".join(str(x) for x in [
                        case, mode, tier, row["reps"], meta["dancers"], meta["layers"], meta["runs"], meta["vertices"], meta["triangles"],
                        '"' + column + '"', sum(cell["n"]), f"{med(cell['mean']):.6g}", f"{med(cell['p50']):.6g}", f"{min(cell['p50']):.6g}",
                        f"{max(cell['p50']):.6g}", f"{med(cell['p95']):.6g}", f"{med(cell['p99']):.6g}", f"{max(cell['max']):.6g}"]) + "\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder")
    parser.add_argument("--columns", default="busy,render,gpu,dt")
    parser.add_argument("--kind", default="steady")
    parser.add_argument("--stats", default="p50,p95,p99,max")
    parser.add_argument("--csv")
    parser.add_argument("--against")
    args = parser.parse_args()
    columns, windows = load(args.folder)
    picked = [c for c in args.columns.split(",") if c in columns]
    table = summarize(windows, columns, args.kind)
    against = None
    if args.against:
        other_columns, other_windows = load(args.against)
        against = summarize(other_windows, other_columns, args.kind)
    spoiled = sum(1 for w in windows if w.get("spoiled"))
    print(f"{args.folder}: {len(windows)} windows, {spoiled} spoiled; columns: {', '.join(columns)}")
    show(table, columns, picked, against, tuple(args.stats.split(",")))
    if args.csv:
        write_csv(args.csv, table, columns)


if __name__ == "__main__":
    main()
