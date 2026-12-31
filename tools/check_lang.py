"""Checks that every text shown to the user has an entry in lang/pl.txt, and that no entry is unused."""
import pathlib
import re
import sys

root = pathlib.Path(__file__).resolve().parent.parent
LITERAL = re.compile(r'"((?:[^"\\]|\\.)*)"')
used = set()


def add(text):
    if re.search(r"[A-Za-z]{2}", text):
        used.add(text.replace('\\"', '"').replace("\\\\", "\\"))


def first_argument(src, start):
    depth, i, in_string = 0, start, False
    while i < len(src):
        c = src[i]
        if in_string:
            if c == "\\":
                i += 1
            elif c == '"':
                in_string = False
        elif c == '"':
            in_string = True
        elif c in "([":
            depth += 1
        elif c in ")]":
            if depth == 0:
                return src[start:i]
            depth -= 1
        elif c == "," and depth == 0:
            return src[start:i]
        i += 1
    return ""


for f in sorted((root / "src").glob("*.cs")):
    if f.name == "Tests.cs":
        continue
    src = f.read_text(encoding="utf-8-sig")
    for m in re.finditer(r"\bL\.[TFN]\(", src):
        for lit in LITERAL.findall(first_argument(src, m.end())):
            add(lit)
    for m in re.finditer(r"SetupList\(\w+, (.*?)\);", src):
        for lit in LITERAL.findall(m.group(1)):
            add(lit)
    for m in re.finditer(r'new Sensitive\(Kind\.\w+, "([^"]+)"|\bAdd\(r, "([^"]+)"|\bLine\("([^"]+)"|\? "(service)" : "(driver)"|NeedAdmin\("[^"]+", "([^"]+)"|History\.Add\(i, i\.Frozen \? "([^"]+)" : "([^"]+)"', src):
        for lit in filter(None, m.groups()):
            add(lit)
used |= {"green", "yellow", "red"}
used.discard("decoy")

have = set()
for line in (root / "lang" / "pl.txt").read_text(encoding="utf-8-sig").splitlines():
    if line and not line.startswith("#"):
        have.add(line.split(" => ", 1)[0])

for text in sorted(used - have):
    print("MISSING:", text)
for text in sorted(have - used):
    print("UNUSED: ", text)
print(f"{len(used)} texts, {len(used - have)} missing, {len(have - used)} unused")
sys.exit(1 if used != have else 0)
