#!/usr/bin/env python3
"""Compare provider test inventories (design D10 of share-provider-tests).

A test name is reduced to a key: the part before the first "(", keeping its last two dot-separated parts
(Class.Method), with the suffix "Specific" removed from the class. The full normalised name keeps the arguments
("Class.Method(args)"), so a theory row counts on its own.

Checks:
- every name in <before>/<Project>.txt is still listed in <after>/<Project>.txt (namespace and the "Specific"
  suffix ignored, arguments kept), or is mapped in renames.txt ("old -> new", full names or Class.Method keys);
- keys listed in only one of the SQLite and PostgreSQL projects must appear in one-sided.md. Without --final, only
  keys of the after lists that one-sided.md does not name are printed (reason "todo" counts as named). With
  --final, keys one-sided before OR after must all have a reason other than "todo", and a key with reason
  "counterpart" must be listed in both projects after.

one-sided.md format: "## <Class>" headings, then bullets "- <Method>: <reason>" or "- *: <reason>" (whole class).
A reason starts with one of: specific, no database, finding, counterpart, todo.

Exit status 1 when a name is missing, or with --final when a one-sided key is unexplained.
"""
import argparse
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SQLITE = "Karu.Data.Sqlite.Tests"
POSTGRES = "Karu.Data.PostgreSql.Tests"
REASONS = ("specific", "no database", "finding", "counterpart", "todo")


def split(name):
    i = name.find("(")
    return (name, "") if i < 0 else (name[:i], name[i:])


def key_of(name):
    head, _ = split(name.strip())
    parts = head.split(".")
    if len(parts) >= 2:
        cls, method = parts[-2], parts[-1]
    else:
        cls, method = "", parts[-1]
    if cls.endswith("Specific") and len(cls) > len("Specific"):
        cls = cls[: -len("Specific")]
    return f"{cls}.{method}"


def norm(name):
    _, args = split(name.strip())
    return key_of(name) + args


def read_list(path):
    with open(path, encoding="utf-8") as f:
        return [line.strip() for line in f if line.strip()]


def read_renames(path):
    full, keys = {}, {}
    if not path or not os.path.exists(path):
        return full, keys
    with open(path, encoding="utf-8") as f:
        for n, line in enumerate(f, 1):
            line = line.split("#", 1)[0].strip()
            if not line:
                continue
            if "->" not in line:
                sys.exit(f"renames.txt:{n}: expected 'old -> new': {line}")
            old, new = (s.strip() for s in line.split("->", 1))
            if "(" in old:
                full[norm(old)] = norm(new)
            else:
                keys[key_of(old)] = key_of(new)
    return full, keys


def renamed(name_norm, full, keys):
    if name_norm in full:
        return full[name_norm]
    head, args = split(name_norm)
    if head in keys:
        return keys[head] + args
    return name_norm


def read_one_sided(path):
    """Return {key: reason}; a whole-class entry is stored as 'Class.*'."""
    out = {}
    if not path or not os.path.exists(path):
        return out
    cls = None
    with open(path, encoding="utf-8") as f:
        for n, line in enumerate(f, 1):
            s = line.strip()
            m = re.match(r"^#{2,}\s+`?([A-Za-z0-9_]+)`?\s*$", s)
            if m:
                cls = m.group(1)
                if cls.endswith("Specific"):
                    cls = cls[: -len("Specific")]
                continue
            m = re.match(r"^[-*]\s+`?([A-Za-z0-9_*]+)`?\s*:\s*(.+)$", s)
            if m and cls:
                reason = m.group(2).strip()
                if not reason.lower().startswith(REASONS):
                    sys.exit(f"one-sided.md:{n}: reason must start with one of {REASONS}: {s}")
                out[f"{cls}.{m.group(1)}"] = reason
    return out


def reason_for(key, table):
    if key in table:
        return table[key]
    cls = key.split(".", 1)[0]
    return table.get(f"{cls}.*")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--before", default=os.path.join(HERE, "before"))
    ap.add_argument("--after", required=True)
    ap.add_argument("--renames", default=os.path.join(HERE, "renames.txt"))
    ap.add_argument("--one-sided", default=os.path.join(HERE, "one-sided.md"))
    ap.add_argument("--final", action="store_true")
    a = ap.parse_args()

    full, keys = read_renames(a.renames)
    table = read_one_sided(a.one_sided)
    bad = 0

    projects = sorted(f[:-4] for f in os.listdir(a.before) if f.endswith(".txt") and f != "results.txt")
    after_keys, before_keys = {}, {}
    for p in projects:
        before = read_list(os.path.join(a.before, p + ".txt"))
        before_keys[p] = {key_of(n) for n in before}
        ap_path = os.path.join(a.after, p + ".txt")
        if not os.path.exists(ap_path):
            print(f"[{p}] no after list, skipped")
            continue
        after = read_list(ap_path)
        after_keys[p] = {key_of(n) for n in after}
        after_norm = {norm(n) for n in after}
        missing = [n for n in before if renamed(norm(n), full, keys) not in after_norm]
        print(f"[{p}] before {len(before)}, after {len(after)}, missing {len(missing)}")
        for n in missing:
            print(f"  MISSING {n}")
        bad += len(missing)

    unexplained = []
    if SQLITE in after_keys and POSTGRES in after_keys:
        s, pg = after_keys[SQLITE], after_keys[POSTGRES]
        after_one = {k: (SQLITE if k in s else POSTGRES) for k in s ^ pg}
        if a.final:
            sb, pb = before_keys.get(SQLITE, set()), before_keys.get(POSTGRES, set())
            before_one = {k: (SQLITE if k in sb else POSTGRES) for k in sb ^ pb}
            for k in sorted(set(after_one) | set(before_one)):
                r = reason_for(k, table)
                side = after_one.get(k) or "both after; " + before_one[k] + " before"
                if r is None or r.lower().startswith("todo"):
                    unexplained.append((k, side, r or "not listed"))
                elif r.lower().startswith("counterpart") and k in after_one:
                    unexplained.append((k, side, "reason 'counterpart' but listed in one project only"))
        else:
            for k in sorted(after_one):
                if reason_for(k, table) is None:
                    unexplained.append((k, after_one[k], "not listed"))
        label = "unexplained" if a.final else "one-sided, not in one-sided.md"
        print(f"[one-sided] {len(after_one)} keys listed in one project only after; {label}: {len(unexplained)}")
        for k, side, why in unexplained:
            print(f"  ONE-SIDED {k} [{side}] {why}")
    if bad or (a.final and unexplained):
        print("RESULT: FAIL")
        return 1
    print("RESULT: OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
