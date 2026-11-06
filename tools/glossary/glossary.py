"""Keep wwwroot/data/glossary.json in step with the app's Marathi content.

    python3 glossary.py check      # exit 1 if any tappable word lacks a meaning or a word type
    python3 glossary.py missing    # print uncovered forms with example lines, as JSON

The tokeniser must match Services/GlossaryService.cs.
"""
import json
import sys
from collections import defaultdict
from pathlib import Path

DATA = Path(__file__).resolve().parents[2] / "wwwroot" / "data"
PUNCT = ".,?!;:'\"“”‘’()…।"


def load(name):
    return json.loads((DATA / f"{name}.json").read_text(encoding="utf-8"))


def tokens(text):
    return [t for t in (w.strip(PUNCT) for w in text.split()) if t]


def sources():
    """(marathi, roman, english) for every phrase-like string a word can be tapped in."""
    for p in load("phrases"):
        yield p["marathiPhrase"], p["pronunciation"], p["englishTranslation"]
    for s in load("sentences"):
        yield " ".join(s["tokens"]), s["pronunciation"], s["english"]
    for w in load("words"):
        yield w["marathiWord"], w["pronunciation"], w["englishTranslation"]
    for e in load("commute"):
        for item in e["lines"] + e["vocab"]:
            yield item["marathi"], item["roman"], item["english"]
    for line in load("lines"):
        yield line["marathi"], line["roman"], line["english"]
    if (DATA / "stories.json").exists():
        for story in load("stories"):
            for line in story["lines"]:
                yield line["marathi"], line["roman"], line["english"]


def fallback():
    """Single words the app already defines; the service falls back to these."""
    known = {}
    for w in load("words"):
        if len(tokens(w["marathiWord"])) == 1:
            known[w["marathiWord"]] = w["englishTranslation"]
    for n in load("numbers"):
        known[n["marathi"]] = str(n["value"])
    for v in load("verbs"):
        known[v["infinitive"]] = v["englishTranslation"]
    for e in load("commute"):
        for v in e["vocab"]:
            if len(tokens(v["marathi"])) == 1:
                known[v["marathi"]] = v["english"]
    return known


def missing():
    glossary = load("glossary") if (DATA / "glossary.json").exists() else {}
    known = fallback()
    out = defaultdict(lambda: {"roman": set(), "examples": []})
    for mr, roman, en in sources():
        mt, rt = tokens(mr), tokens(roman)
        for i, t in enumerate(mt):
            if t in glossary or t in known:
                continue
            entry = out[t]
            if len(mt) == len(rt):
                entry["roman"].add(rt[i])
            if len(entry["examples"]) < 2:
                entry["examples"].append({"mr": mr, "en": en})
    return {k: {"roman": sorted(v["roman"]), "examples": v["examples"]} for k, v in out.items()}


if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "check"
    gaps = missing()
    if cmd == "missing":
        print(json.dumps(gaps, ensure_ascii=False, indent=1))
    else:
        glossary, known = load("glossary"), fallback()
        # Entries without "en" only add a word type to a word another deck already defines.
        orphans = [k for k, v in glossary.items() if not v.get("en") and k not in known]
        untyped = [k for k, v in glossary.items() if "pos" not in v]
        if gaps or orphans or untyped:
            if gaps: print(f"{len(gaps)} forms have no meaning: {', '.join(list(gaps)[:30])}")
            if orphans: print(f"{len(orphans)} entries have no meaning anywhere: {', '.join(orphans[:30])}")
            if untyped: print(f"{len(untyped)} entries have no word type: {', '.join(untyped[:30])}")
            sys.exit(1)
        print("every tappable word has a meaning and a word type")
