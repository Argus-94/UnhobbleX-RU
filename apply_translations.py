#!/usr/bin/env python3
"""Merge translation dicts and apply to panel-src/*.cs by decoded literal value.
Safety exclusions (context-aware) are applied manually after this run:
 - Scenes.cs picker item "Default" IS translated to display text; functional
   mapping back to "Default" is added by hand at launch sites.
 - Benchmarks.cs SsaaSummary comparison "Default" must stay English.
Fragments resolved: ' takes ' -> part2 sense, ' to ' -> ' до '.
"""
import sys, glob, re, os, json
sys.path.insert(0, '/workspace/UnhobbleX-ru')
from parse_literals import parse_literals
import translations_part1 as p1
import translations_part2 as p2
import translations_part2b as p2b
import translations_part2c as p2c

merged = {}
for d in (p1.T, p2.T2, p2b.T2B, p2c.T2C):
    for k, v in d.items():
        merged.setdefault(k, v)
# resolved conflicts
merged[' takes '] = '» принимает значения от '
merged[' to '] = ' до '
# 'value' is ArgumentOutOfRangeException paramName in Mafia2Profile.cs:113 - keep English there.
# Handled by file-level exclusion below.
FILE_EXCLUDE = {
    'Mafia2Profile.cs': {'value'},
}

def encode_csharp(value, verbatim):
    # preserve placeholders etc; escape for regular string
    out = []
    for ch in value:
        if ch == '\\': out.append('\\\\')
        elif ch == '"': out.append('\\"')
        elif ch == '\n': out.append('\\n')
        elif ch == '\r': out.append('\\r')
        elif ch == '\t': out.append('\\t')
        elif ch == '\0': out.append('\\0')
        elif ord(ch) < 32: out.append('\\u%04x' % ord(ch))
        else: out.append(ch)
    body = ''.join(out)
    if verbatim:
        # convert to regular literal (safe: we escaped quotes/backslashes)
        return '"' + body + '"'
    return '"' + body + '"'

def placeholder_sig(s):
    return sorted(re.findall(r'\{\d+[^}]*\}', s))

total = 0
report = {}
for path in sorted(glob.glob('/workspace/UnhobbleX-ru/panel-src/*.cs')):
    fname = os.path.basename(path)
    text = open(path, encoding='utf-8-sig').read()
    bom = open(path,'rb').read(3) == b'\xef\xbb\xbf'
    lits = parse_literals(text)
    excl = FILE_EXCLUDE.get(fname, set())
    repls = []
    for (start, end, raw, decoded, verbatim) in lits:
        if decoded in excl: continue
        if decoded in merged:
            newv = merged[decoded]
            if placeholder_sig(decoded) != placeholder_sig(newv):
                print(f"WARN placeholder mismatch {fname}: {decoded[:80]!r} -> {newv[:80]!r}")
                continue
            repls.append((start, end, encode_csharp(newv, verbatim)))
    # apply reverse
    newtext = text
    for (s, e, r) in sorted(repls, reverse=True):
        newtext = newtext[:s] + r + newtext[e:]
    if repls:
        with open(path, 'w', encoding='utf-8-sig' if bom else 'utf-8', newline='') as f:
            f.write(newtext)
    report[fname] = len(repls)
    total += len(repls)
    print(fname, len(repls), "literals replaced")
print("TOTAL", total)
json.dump(report, open('/workspace/UnhobbleX-ru/apply_report.json','w'), ensure_ascii=False, indent=1)
