"""Names the part of a music file that repeats when the game loops it.

The game (NativeAudioSample) reads the Vorbis comments LOOPSTART and LOOPLENGTH, in samples: a
looping play runs the lead-in once and then goes round [LOOPSTART, LOOPSTART + LOOPLENGTH).

  python3 Tools/audio-loop/loop_points.py tag FILE START LENGTH
      Writes the two comments into FILE (.ogg, or a .bytes holding one). The audio is not encoded again.
  python3 Tools/audio-loop/loop_points.py join LEAD_IN LOOP OUT
      Makes OUT from a lead-in file and the file of the part that repeats (YataiDON's NAME_start.ogg
      and NAME.ogg), with the comments set to where the second begins. Encodes once (Vorbis).
  python3 Tools/audio-loop/loop_points.py show FILE...
      Prints each file's length and loop points.

Needs ffmpeg and ffprobe on the PATH.
"""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def probe(path):
    out = subprocess.run(["ffprobe", "-v", "error", "-select_streams", "a:0", "-show_entries",
                          "stream=duration_ts,sample_rate,channels:stream_tags", "-of", "json", str(path)],
                         check=True, capture_output=True, text=True).stdout
    stream = json.loads(out)["streams"][0]
    tags = {key.upper(): value for key, value in stream.get("tags", {}).items()}
    return int(stream["duration_ts"]), int(stream["sample_rate"]), int(stream["channels"]), tags


def write(arguments, out, start, length):
    """Runs ffmpeg into a file beside `out`, then puts it in its place. Bit-exact output: the same
    input gives the same bytes, so copies of one file stay one object in Git LFS."""
    out = Path(out)
    handle, name = tempfile.mkstemp(suffix=".ogg", dir=out.parent)
    os.close(handle)
    try:
        subprocess.run(["ffmpeg", "-v", "error", "-y", *arguments, "-map_metadata", "-1",
                        "-metadata:s:a:0", f"LOOPSTART={start}", "-metadata:s:a:0", f"LOOPLENGTH={length}",
                        "-fflags", "+bitexact", "-f", "ogg", name], check=True)
        os.replace(name, out)
    finally:
        if os.path.exists(name):
            os.remove(name)


def tag(path, start, length):
    samples = probe(path)[0]
    if not 0 <= start < start + length <= samples:
        raise SystemExit(f"{path}: {start}+{length} is outside its {samples} samples")
    write(["-i", str(path), "-map", "0:a:0", "-c", "copy"], path, start, length)
    if probe(path)[0] != samples:
        raise SystemExit(f"{path}: the length changed")


def join(lead_in, loop, out):
    (first, rate, channels, _), (second, loop_rate, loop_channels, _) = probe(lead_in), probe(loop)
    if (rate, channels) != (loop_rate, loop_channels):
        raise SystemExit(f"{lead_in} and {loop} differ in sample rate or channels")
    write(["-i", str(lead_in), "-i", str(loop), "-filter_complex", "[0:a:0][1:a:0]concat=n=2:v=0:a=1",
           "-c:a", "libvorbis", "-q:a", "4"], out, first, second)
    if probe(out)[0] != first + second:
        raise SystemExit(f"{out}: {probe(out)[0]} samples, not {first + second}")


def main():
    command, arguments = (sys.argv[1], sys.argv[2:]) if len(sys.argv) > 1 else ("", [])
    if command == "tag" and len(arguments) == 3:
        tag(arguments[0], int(arguments[1]), int(arguments[2]))
    elif command == "join" and len(arguments) == 3:
        join(*arguments)
    elif command == "show" and arguments:
        for path in arguments:
            samples, rate, _, tags = probe(path)
            print(path, samples, f"{samples / rate:.3f}s", tags.get("LOOPSTART", "-"), tags.get("LOOPLENGTH", "-"))
    else:
        raise SystemExit(__doc__)


if __name__ == "__main__":
    main()
