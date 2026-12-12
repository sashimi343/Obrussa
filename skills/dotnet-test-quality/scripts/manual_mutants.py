"""Apply mutants one at a time, run the tests, and report whether each mutant is killed.

Use this to verify mutants that a mutation testing tool reports as "survived" but may never have been
activated (static initializers, EF Core model building, ...). The source file is always restored.

Usage:
  python manual_mutants.py <repoRoot> <mutants.tsv> [test command ...]

  mutants.tsv: one mutant per line, tab separated: label, file (relative to repoRoot), old text, new text.
               "old text" must appear exactly once in the file. Use \\t / \\n for a tab / newline.
  test command: defaults to "dotnet test". Pass e.g. "dotnet test --project tests/Foo.Tests".

Result per mutant: KILLED (tests failed), SURVIVED (tests passed), BUILD ERROR (does not compile),
SKIP (old text not found exactly once). Judged by the exit code, so it does not depend on the output language.
"""
import pathlib
import re
import subprocess
import sys


def unescape(text: str) -> str:
    return text.replace("\\t", "\t").replace("\\n", "\n")


def main() -> int:
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    repo = pathlib.Path(sys.argv[1]).resolve()
    lines = pathlib.Path(sys.argv[2]).read_text(encoding="utf-8").splitlines()
    command = sys.argv[3:] or ["dotnet", "test"]

    survived = 0
    for line in filter(str.strip, lines):
        label, rel, old, new = (unescape(x) for x in line.split("\t"))
        path = repo / rel
        original = path.read_bytes()
        text = original.decode("utf-8-sig")
        count = text.count(old)
        if count != 1:
            print(f"{label}: SKIP (old text found {count} times)")
            continue

        bom = b"\xef\xbb\xbf" if original.startswith(b"\xef\xbb\xbf") else b""
        path.write_bytes(bom + text.replace(old, new).encode("utf-8"))
        try:
            result = subprocess.run(command, cwd=repo, capture_output=True, text=True, encoding="utf-8", errors="replace")
        finally:
            path.write_bytes(original)

        output = result.stdout + result.stderr
        if re.search(r"error CS\d+", output):
            status = "BUILD ERROR"
        elif result.returncode != 0:
            status = "KILLED"
        else:
            status = "SURVIVED"
            survived += 1
        print(f"{label}: {status}")

    return 1 if survived else 0


if __name__ == "__main__":
    sys.exit(main())
