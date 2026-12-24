"""Fail the release gate if a project or dependency-backed case did not run."""
import os
from pathlib import Path
import sys
from xml.etree import ElementTree

files = list(Path(sys.argv[1]).glob("*.trx"))
if len(files) != 4:
    raise SystemExit(f"Expected four project TRX files in a fresh directory, found {len(files)}")
for path in files:
    suite = ElementTree.parse(path)
    cases = suite.findall(".//{*}UnitTestResult")
    failed = [case.attrib["testName"] for case in cases if case.get("outcome") != "Passed"]
    if not cases or failed:
        raise SystemExit(f"{path.name}: {len(cases)} cases, incomplete: {failed}. Check OC_* prerequisites in Runbook.md")
    print(path.name, len(cases), "passed")
root = Path(os.environ["OC_REPORT_DIR"])
for report in ("history.log", "load.log", "processing.log", "print.log", "print.sample", "browse.xml", "limits.log", "search-io.log", "archive.log"):
    if not (root / report).is_file():
        raise SystemExit("Missing full verification output: " + report)
load = (root / "load.log").read_text()
if "photos 12 " not in load:
    raise SystemExit("Missing large album check. Generate fixtures with --large.")
required = {"login", "gallery", "category", "media", "book-page", "stats", "search", "activities",
            "five-parallel", "two-reads-one-write", "mixed-percentiles"}
for line in (load + "\n" + (root / "history.log").read_text()).splitlines():
    columns = line.split()
    if columns and columns[0] in required:
        name, count, _, p95, _ = columns
        if int(count) < 10 or not 0 <= float(p95) < 500:
            raise SystemExit(f"Review NFR-03 measurements for {name}: n={count}, P95={p95} ms")
        required.remove(name)
if required:
    raise SystemExit(f"Missing NFR-03 samples: {sorted(required)}")
