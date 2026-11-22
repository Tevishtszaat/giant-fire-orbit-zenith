#!/usr/bin/env python3
"""Small, careful edits the installer has to make.

launch-options  FILE   prepend the Proton winhttp override for app 383120
eac-reg         FILE   set UseEAC to 0 in a Wine user.reg

Exits 0 on a change or a no-op that is already correct.
Exits 2 when the Steam app block is not in the file yet.
Exits 1 on a file we refuse to touch.
"""
import sys

APP = "383120"
OVERRIDE = 'WINEDLLOVERRIDES="winhttp=n,b"'
EAC_VALUE = '"UseEAC_h2934528033"=dword:00000000'
EAC_HEADER = "[Software\\\\Eleon Game Studios\\\\Empyrion - Galactic Survival]"


def tokens(text):
    i = 0
    n = len(text)
    while i < n:
        c = text[i]
        if c == '"':
            j = i + 1
            buf = []
            while j < n:
                if text[j] == "\\" and j + 1 < n:
                    buf.append(text[j + 1])
                    j += 2
                    continue
                if text[j] == '"':
                    yield ("str", i, j + 1, "".join(buf))
                    i = j + 1
                    break
                buf.append(text[j])
                j += 1
            else:
                raise ValueError("unterminated string")
            continue
        if c in "{}":
            yield (c, i, i + 1, c)
        i += 1


def escape_vdf(value):
    return '"' + value.replace("\\", "\\\\").replace('"', '\\"') + '"'


def merge_launch(existing):
    # Wine's override key is the module name, not the file name.
    # "winhttp.dll=n,b" does not load Doorstop, so BepInEx never writes a log.
    existing = (existing or "").replace("winhttp.dll", "winhttp").strip()
    low = existing.lower()
    if "winhttp=n,b" in low or "winhttp=n" in low:
        return existing
    if not existing:
        return OVERRIDE + " %command%"
    if "%command%" in existing:
        return existing.replace("%command%", OVERRIDE + " %command%", 1)
    return existing + " " + OVERRIDE + " %command%"


def patch_launch_options(text):
    parsed = list(tokens(text))
    blocks = []
    stack = []
    for idx, tok in enumerate(parsed):
        kind, start, end, val = tok
        if kind == "{":
            stack.append(idx)
        elif kind == "}":
            if not stack:
                raise ValueError("unbalanced braces")
            open_idx = stack.pop()
            if open_idx > 0 and parsed[open_idx - 1][0] == "str" and parsed[open_idx - 1][3] == APP:
                blocks.append((parsed[open_idx][1], start))
    if not blocks:
        return None
    # Edit from the end so earlier spans stay valid.
    for brace, close in reversed(blocks):
        inner = [(k, s, e, v) for (k, s, e, v) in parsed if brace < s and e <= close]
        launch = None
        for n in range(len(inner) - 1):
            if inner[n][0] == "str" and inner[n][3] == "LaunchOptions" and inner[n + 1][0] == "str":
                launch = inner[n + 1]
                break
        if launch is not None:
            _, s, e, current = launch
            merged = merge_launch(current)
            if merged == current:
                continue
            text = text[:s] + escape_vdf(merged) + text[e:]
            continue
        line_end = text.find("\n", brace)
        if line_end < 0:
            line_end = brace
        nxt = line_end + 1
        indent = ""
        while nxt < len(text) and text[nxt] in " \t":
            indent += text[nxt]
            nxt += 1
        if not indent:
            indent = "\t\t\t\t"
        insert = "\n" + indent + '"LaunchOptions"\t\t' + escape_vdf(OVERRIDE + " %command%")
        text = text[: line_end] + insert + text[line_end:]
    return text


def patch_user_reg(text):
    if "WINE REGISTRY" not in text[:200]:
        raise ValueError("not a Wine registry")
    lines = text.splitlines(keepends=True)
    header_at = None
    for i, line in enumerate(lines):
        stripped = line.lstrip("\ufeff").rstrip("\r\n")
        if stripped.startswith(EAC_HEADER):
            header_at = i
            break
    if header_at is None:
        if text and not text.endswith("\n"):
            text += "\n"
        text += "\n" + EAC_HEADER + " 1\n" + EAC_VALUE + "\n"
        return text
    end = len(lines)
    for j in range(header_at + 1, len(lines)):
        probe = lines[j].lstrip()
        if probe.startswith("["):
            end = j
            break
    for j in range(header_at + 1, end):
        if lines[j].lstrip().startswith('"UseEAC_h2934528033"'):
            nl = "\n" if lines[j].endswith("\n") else ""
            # Preserve a CR if the file is CRLF.
            cr = "\r" if lines[j].endswith("\r\n") else ""
            lines[j] = EAC_VALUE + cr + ("\n" if lines[j].endswith("\n") else "")
            return "".join(lines)
    nl = lines[header_at].endswith("\n")
    lines.insert(header_at + 1, EAC_VALUE + ("\n" if nl or True else ""))
    return "".join(lines)


def rewrite(path, mutator):
    with open(path, "r", encoding="utf-8", newline="") as fh:
        original = fh.read()
    if "\x00" in original[:400]:
        raise ValueError("file looks like UTF-16; left untouched")
    updated = mutator(original)
    if updated is None:
        return "missing-app"
    if updated == original:
        return "unchanged"
    backup = path + ".hullwalker.bak"
    try:
        with open(backup, "x", encoding="utf-8", newline="") as fh:
            fh.write(original)
    except FileExistsError:
        pass
    with open(path, "w", encoding="utf-8", newline="") as fh:
        fh.write(updated)
    return "updated"


def main(argv):
    if len(argv) != 3:
        print("usage: patchcfg.py launch-options|eac-reg FILE", file=sys.stderr)
        return 1
    cmd, path = argv[1], argv[2]
    try:
        if cmd == "launch-options":
            status = rewrite(path, patch_launch_options)
        elif cmd == "eac-reg":
            status = rewrite(path, patch_user_reg)
        else:
            print("unknown command", file=sys.stderr)
            return 1
    except (OSError, ValueError) as exc:
        print(str(exc), file=sys.stderr)
        return 1
    print(status)
    return 2 if status == "missing-app" else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
