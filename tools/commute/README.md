# Commute audio

Builds the guided listening tracks for the Commute page from `wwwroot/data/commute.json`.

```bash
python3 -m venv .venv && .venv/bin/pip install -r requirements.txt
.venv/bin/python build_audio.py                # only audio that is missing or stale
.venv/bin/python build_audio.py --recall-only  # leave the listening episodes alone
.venv/bin/python build_audio.py --force        # rebuild the listening episodes too
```

On Windows the venv can live outside the repo, for example `C:\dev\tools\commute-venv`.

Needs internet (Microsoft Edge neural voices). Output goes to `wwwroot/audio/commute/`:
`<id>.mp3` plus `<id>.json` with the start time of every segment, which the player uses
to highlight the current line. Clips are cached in `.cache/` so edits only re-voice changed lines.

## Recall tracks

English, a silent pause to say it in Marathi, then the Marathi twice. `recall.json` holds the
settings: which lines count as short (`maxWords`, in Marathi words), the mix tracks, and the spoken
hints (keyed by the line's English) for gender or formal/informal "you". When you add or edit lines,
check the new English points to one answer and add a hint if not.

Output: `<id>-recall.mp3` and `.json` per episode and mix, plus `recall.json` listing them.
A track rebuilds only when its script changes. Episodes with fewer than `minLines` short lines get none.
