"""Render each Commute episode into one guided, hands-free mp3 plus a segment timing file.

Track shape: full dialogue -> every line (slow Marathi, English, Marathi again, pause to repeat)
-> full dialogue again.

Also renders recall tracks (<id>-recall.mp3, and mix-N-recall.mp3 across episodes): English -> silent
pause to say it in Marathi -> Marathi -> Marathi again. See README.md for usage.
"""
import argparse
import array
import asyncio
import hashlib
import json
import random
import subprocess
from pathlib import Path

import edge_tts
import imageio_ffmpeg

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "wwwroot/data/commute.json"
OUT = ROOT / "wwwroot/audio/commute"
CACHE = Path(__file__).resolve().parent / ".cache"

VOICES = {"male": "mr-IN-ManoharNeural", "female": "mr-IN-AarohiNeural"}
ENGLISH = "en-IN-NeerjaNeural"
SLOW = "-30%"

RATE = 24000  # edge-tts output; everything is decoded to 16-bit mono PCM at this rate
FFMPEG = imageio_ffmpeg.get_ffmpeg_exe()


async def clip_pcm(text: str, voice: str | tuple, rate: str = "+0%") -> bytes:
    voice, pitch = voice if isinstance(voice, tuple) else (voice, "+0Hz")
    key = hashlib.sha1(f"{voice}|{rate}|{pitch}|{text}".encode()).hexdigest()
    mp3 = CACHE / f"{key}.mp3"
    if mp3.exists() and mp3.stat().st_size == 0:
        mp3.unlink()  # left behind by an interrupted download
    for attempt in range(3):
        if mp3.exists():
            break
        try:
            await edge_tts.Communicate(text, voice, rate=rate, pitch=pitch).save(str(mp3))
        except edge_tts.exceptions.NoAudioReceived:
            mp3.unlink(missing_ok=True)
            if attempt == 2:
                raise RuntimeError(f"no audio for {voice} {rate} {pitch}: {text!r}")
            await asyncio.sleep(2)
    return subprocess.run(
        [FFMPEG, "-v", "error", "-i", str(mp3), "-ar", str(RATE), "-ac", "1", "-f", "s16le", "-"],
        check=True, capture_output=True).stdout


def silence(seconds: float) -> bytes:
    return b"\x00\x00" * int(RATE * seconds)


class Track:
    def __init__(self):
        self.pcm = bytearray()
        self.segments = []

    @property
    def now(self) -> float:
        return round(len(self.pcm) / 2 / RATE, 2)

    def add(self, audio: bytes, phase: str, line: int = -1, gap: float = 0.0):
        self.segments.append({"t": self.now, "phase": phase, "line": line})
        self.pcm += audio + silence(gap)


def voices_of(ep: dict):
    speakers = ep["speakers"]
    # There is one voice per gender, so a second same-gender speaker is pitched down to tell them apart.
    first = next(iter(speakers.values()))["voice"]
    pitch = {k: "-12Hz" if i > 0 and v["voice"] == first else "+0Hz" for i, (k, v) in enumerate(speakers.items())}
    return lambda line: (VOICES[speakers[line["speaker"]]["voice"]], pitch[line["speaker"]])


def encode(pcm: bytes, path: Path, bitrate: str):
    subprocess.run(
        [FFMPEG, "-v", "error", "-y", "-f", "s16le", "-ar", str(RATE), "-ac", "1", "-i", "-",
         "-b:a", bitrate, str(path)],
        input=pcm, check=True)


async def build(ep: dict):
    lines = ep["lines"]
    voice_of = voices_of(ep)
    t = Track()

    async def full_pass(label: str):
        t.add(await clip_pcm(label, ENGLISH), "cue", gap=0.8)
        for i, line in enumerate(lines):
            t.add(await clip_pcm(line["marathi"], voice_of(line)), "full", i, gap=0.6)

    await full_pass(f"{ep['title']}. First, just listen.")
    t.pcm += silence(1.0)

    t.add(await clip_pcm("Now, line by line. Repeat each line in the pause.", ENGLISH), "cue", gap=1.0)
    for i, line in enumerate(lines):
        marathi, voice = line["marathi"], voice_of(line)
        t.add(await clip_pcm(marathi, voice, SLOW), "slow", i, gap=0.7)
        t.add(await clip_pcm(line["english"], ENGLISH), "english", i, gap=0.7)
        repeat = await clip_pcm(marathi, voice)
        # Pause long enough to say the line back yourself.
        t.add(repeat, "repeat", i, gap=max(1.5, len(repeat) / 2 / RATE + 0.5))

    t.pcm += silence(1.0)
    await full_pass("Now once more, all the way through.")
    t.add(await clip_pcm("End of episode.", ENGLISH), "cue", gap=0.5)

    OUT.mkdir(parents=True, exist_ok=True)
    encode(bytes(t.pcm), OUT / f"{ep['id']}.mp3", "32k")
    timing = {"source": source_hash(ep), "duration": t.now, "segments": t.segments}
    (OUT / f"{ep['id']}.json").write_text(json.dumps(timing, ensure_ascii=False), encoding="utf-8")
    print(f"{ep['id']}: {t.now / 60:.1f} min")


def source_hash(ep: dict) -> str:
    return hashlib.sha1(json.dumps(ep, sort_keys=True, ensure_ascii=False).encode()).hexdigest()[:12]


def is_stale(ep: dict) -> bool:
    timing = OUT / f"{ep['id']}.json"
    if not timing.exists() or not (OUT / f"{ep['id']}.mp3").exists():
        return True
    return json.loads(timing.read_text(encoding="utf-8")).get("source") != source_hash(ep)


# ---------------------------------------------------------------------------------------------
# Recall tracks: English, a silent pause to say it in Marathi, then the Marathi twice.

RECALL = Path(__file__).resolve().parent / "recall.json"
RECALL_BITRATE = "24k"
RECALL_FORMAT = 1  # bump when the pauses or track shape change, so recall tracks rebuild
INTRO = "You will hear English. Say it in Marathi in the pause, then listen."
OUTRO = "End of recall practice."


def trim(pcm: bytes, threshold: int = 250) -> bytes:
    """Cut the dead air edge-tts leaves around a clip, so pauses are what we set and files stay small."""
    samples = array.array("h", pcm)
    loud = [i for i, s in enumerate(samples) if abs(s) > threshold]
    if not loud:
        raise RuntimeError("silent clip")
    margin = int(RATE * 0.08)
    return samples[max(0, loud[0] - margin):loud[-1] + margin].tobytes()


def seconds(pcm: bytes) -> float:
    return len(pcm) / 2 / RATE


def recall_lines(ep: dict, cfg: dict) -> list[dict]:
    """The short lines of an episode, each with its voice and any hint needed to pin down one answer."""
    hints = cfg["hints"].get(ep["id"], {})
    unused = set(hints) - {l["english"] for l in ep["lines"]}
    if unused:
        print(f"warning: {ep['id']} has hints for lines that no longer exist: {sorted(unused)}")
    voice_of = voices_of(ep)
    return [
        {"episode": ep["id"], "speaker": line["speaker"], "marathi": line["marathi"], "roman": line["roman"],
         "english": line["english"], "hint": hints.get(line["english"], ""), "voice": voice_of(line)}
        for line in ep["lines"] if len(line["marathi"].split()) <= cfg["maxWords"]
    ]


def mix_lines(mix: dict, by_episode: dict, per_episode: int = 5) -> list[dict]:
    rng = random.Random(mix["id"])  # fixed seed, so the same script always gives the same track
    picked = []
    for ep_id in mix["episodes"]:
        pool = by_episode[ep_id]
        picked += rng.sample(pool, min(per_episode, len(pool)))
    rng.shuffle(picked)
    return picked


def recall_hash(title: str, lines: list[dict]) -> str:
    script = [RECALL_FORMAT, RECALL_BITRATE, ENGLISH, title, INTRO, OUTRO, lines]
    return hashlib.sha1(json.dumps(script, sort_keys=True, ensure_ascii=False).encode()).hexdigest()[:12]


async def build_recall(track_id: str, title: str, lines: list[dict]) -> float:
    """Writes <id>-recall.mp3 and .json unless they already match the script. Returns the duration."""
    mp3, timing_file = OUT / f"{track_id}-recall.mp3", OUT / f"{track_id}-recall.json"
    source = recall_hash(title, lines)
    if mp3.exists() and timing_file.exists():
        old = json.loads(timing_file.read_text(encoding="utf-8"))
        if old.get("source") == source:
            return old["duration"]

    async def say(text, voice=ENGLISH):
        return trim(await clip_pcm(text, voice))

    t = Track()
    t.add(await say(f"Recall practice: {title}. {INTRO}"), "cue", gap=1.2)
    for i, line in enumerate(lines):
        marathi = await say(line["marathi"], tuple(line["voice"]))
        prompt = await say(line["english"])
        if line["hint"]:
            prompt += silence(0.35) + await say(line["hint"])
        # The silent pause belongs to the "ask" segment.
        t.add(prompt, "ask", i, gap=1.5 * seconds(marathi) + 1.5)
        t.add(marathi + silence(0.8) + marathi, "answer", i, gap=max(1.5, seconds(marathi) + 0.5))
    t.add(await say(OUTRO), "cue", gap=0.5)

    OUT.mkdir(parents=True, exist_ok=True)
    encode(bytes(t.pcm), mp3, RECALL_BITRATE)
    timing = {"source": source, "duration": t.now, "segments": t.segments,
              "lines": [{k: v for k, v in line.items() if k != "voice"} for line in lines]}
    timing_file.write_text(json.dumps(timing, ensure_ascii=False), encoding="utf-8")
    print(f"{track_id}-recall: {len(lines)} lines, {t.now / 60:.1f} min")
    return t.now


async def build_all_recall(episodes: list[dict], only: list[str]):
    cfg = json.loads(RECALL.read_text(encoding="utf-8"))
    by_episode = {ep["id"]: recall_lines(ep, cfg) for ep in episodes}
    index_file = OUT / "recall.json"
    index = {"episodes": {}, "mixes": []}
    if only and index_file.exists():
        index = json.loads(index_file.read_text(encoding="utf-8"))

    for ep in episodes:
        if only and ep["id"] not in only:
            continue
        lines = by_episode[ep["id"]]
        # Long narration has too few short lines to be worth a track.
        if len(lines) < cfg["minLines"]:
            print(f"{ep['id']}: no recall track ({len(lines)} short lines)")
            index["episodes"].pop(ep["id"], None)
            continue
        index["episodes"][ep["id"]] = await build_recall(ep["id"], ep["title"], lines)

    for mix in cfg["mixes"]:
        if only and mix["id"] not in only and not set(only) & set(mix["episodes"]):
            continue
        duration = await build_recall(mix["id"], f"mix, {mix['title']}", mix_lines(mix, by_episode))
        entry = {"id": mix["id"], "title": mix["title"], "duration": duration}
        index["mixes"] = sorted([m for m in index["mixes"] if m["id"] != mix["id"]] + [entry], key=lambda m: m["id"])

    index_file.write_text(json.dumps(index, ensure_ascii=False), encoding="utf-8")


async def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--force", action="store_true", help="rebuild the listening episodes even if current")
    parser.add_argument("--recall-only", action="store_true", help="leave the listening episodes alone")
    parser.add_argument("ids", nargs="*", help="only these episode or mix ids")
    args = parser.parse_args()

    CACHE.mkdir(exist_ok=True)
    episodes = json.loads(SOURCE.read_text(encoding="utf-8"))
    if not args.recall_only:
        for ep in episodes:
            if args.ids and ep["id"] not in args.ids:
                continue
            if args.force or is_stale(ep):
                await build(ep)
    await build_all_recall(episodes, args.ids)


if __name__ == "__main__":
    asyncio.run(main())
