#!/usr/bin/env python3
"""The windows recorded as the clear line is crossed (cross-up) and dropped again (cross-down): for each, the
worst frames of its first half second (the fade) against the rest of the window.

    crossings.py <run folder> [--column busy]"""
import argparse, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import analyze


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder")
    parser.add_argument("--column", default="busy")
    args = parser.parse_args()
    columns, windows = analyze.load(args.folder)
    factor = analyze.scale(args.column)
    print(f"| case | kind | # | frames | {args.column} first frame | max in 0.5 s (frame) | p95 in 0.5 s | p50 after | p95 after | dt max in 0.5 s | dt max after |")
    print("|---|---|---|---|---|---|---|---|---|---|---|")
    for window in windows:
        if not window["kind"].startswith("cross"):
            continue
        values = [v * factor for v in window["data"][args.column]]
        dt = list(window["data"]["dt"])
        # The markers are a frame behind the frame they are stored with; the fade is the first 0.5 s (60 frames at 120 Hz).
        split = 0
        elapsed = 0.0
        while split < len(dt) and elapsed < 500:
            elapsed += dt[split]
            split += 1
        head, tail = values[1:split + 1], values[split + 1:]
        worst = max(range(len(head)), key=lambda i: head[i])
        print(f"| {window['case']} | {window['kind']} | {window['rep']} | {window['frames']} | {head[0]:.3f} | {head[worst]:.3f} ({worst}) | "
              f"{analyze.percentile(sorted(head), 0.95):.3f} | {analyze.percentile(sorted(tail), 0.5):.3f} | {analyze.percentile(sorted(tail), 0.95):.3f} | "
              f"{max(dt[:split]):.2f} | {max(dt[split:]):.2f} |")


if __name__ == "__main__":
    main()
