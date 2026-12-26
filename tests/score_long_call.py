"""Score --long-call against Rev's NLP and RTTM references without printing speech.

Uses numpy, scipy and rapidfuzz. No network, audio upload, or corpus-specific
word replacements. Pass the output JSON path and the reference .nlp path.
"""
import argparse
import collections
import json
import re
import unicodedata
from pathlib import Path

import numpy as np
from rapidfuzz.distance import Levenshtein
from scipy.optimize import linear_sum_assignment


def words(text):
    clean = unicodedata.normalize("NFKC", text).casefold()
    clean = clean.replace("’", "").replace("'", "")
    return re.findall(r"[^\W_]+", clean)


def diarization(ref, hyp):
    # Frame centers at 10 ms resolution. Include overlaps, no forgiveness collar.
    length = int(100 * max(end for _, end, _ in ref + hyp)) + 1

    def tracks(rows):
        ids = sorted({label for _, _, label in rows})
        m = np.zeros((len(ids), length), dtype=np.float32)
        for start, end, label in rows:
            m[ids.index(label), round(start * 100):round(end * 100)] = 1
        return ids, m

    ids, r = tracks(ref)
    out, h = tracks(hyp)
    matrix = r @ h.T
    # Uncertain labels do not count as an identified person.
    for j, label in enumerate(out):
        if not label.startswith("Speaker "):
            matrix[:, j] = 0
    i, j = linear_sum_assignment(matrix, maximize=True)
    ref_count, hyp_count = r.sum(axis=0), h.sum(axis=0)
    matched = matrix[i, j].sum()
    miss = np.maximum(ref_count - hyp_count, 0).sum()
    false_alarm = np.maximum(hyp_count - ref_count, 0).sum()
    confusion = np.minimum(ref_count, hyp_count).sum() - matched
    scale = 100.0 / ref_count.sum()
    print(f"Reference speakers {len(ids)}, predicted {sum(k.startswith('Speaker ') for k in out)}")
    print(f"DER {(miss+false_alarm+confusion)*scale:.2f}% (miss {miss*scale:.2f}, "
          f"false alarm {false_alarm*scale:.2f}, confusion {confusion*scale:.2f})")
    return {out[b]: ids[a] for a, b in zip(i, j) if matrix[a, b] > 0}


def transcript(reference, saved, mapping):
    lines = reference.read_text(encoding="utf-8-sig").splitlines()[1:]
    ref = [(w, line.split("|")[1]) for line in lines if "|" in line
           for w in words(line.split("|")[0])]
    rows = re.findall(r"^\[(\d+):(\d\d):(\d\d)\] ([^\n:]*): (.*)$",
                      saved.read_text(encoding="utf-8-sig").split("## Transcript", 1)[1], re.M)
    times = [int(h)*3600 + int(m)*60 + int(s) for h, m, s, _, _ in rows]
    hyp = [(w, mapping.get(speaker.split(" · ")[-1])) for _, _, _, speaker, text in rows
           for w in words(text)]
    a = [w for w, _ in ref]
    b = [w for w, _ in hyp]
    ops = Levenshtein.opcodes(a, b)
    edits = collections.Counter()
    aligned, correct, tail = 0, 0, 0
    max_deleted = 0
    for tag, s, e, t, u in ops:
        if tag == "equal":
            aligned += e-s
            correct += sum(ref[x][1] == hyp[t+x-s][1] for x in range(s, e))
            tail += max(0, e - max(s, len(ref)-250))
        else:
            edits[tag] += max(e-s, u-t)
            if tag == "delete":
                max_deleted = max(max_deleted, e-s)
    print(f"Rows {len(times)}, first/last seconds {times[0]}/{times[-1]}, "
          f"out-of-order {sum(x>y for x, y in zip(times, times[1:]))}")
    print(f"Reference {len(ref)}, hypothesis {len(hyp)}, WER {sum(edits.values())*100/len(ref):.2f}% "
          f"(S {edits['replace']}, D {edits['delete']}, I {edits['insert']})")
    print(f"Longest consecutive deletion {max_deleted} words. Last 250 reference words matched {tail}.")
    print(f"Correct speaker on equal words {correct}/{aligned} ({correct*100/max(1,aligned):.2f}%)")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("turns", type=Path)
    parser.add_argument("reference", type=Path)
    args = parser.parse_args()
    data = json.loads(args.turns.read_text(encoding="utf-8-sig"))
    ref = []
    for line in args.reference.with_suffix(".rttm").read_text().splitlines():
        p = line.split()
        if p and p[0] == "SPEAKER":
            ref.append((float(p[3]), float(p[3])+float(p[4]), p[7]))
    mapping = diarization(ref, [(v["Start"], v["End"], v["Label"]) for v in data])
    note = args.turns.with_suffix(".md")
    if note.exists():
        transcript(args.reference, note, mapping)
