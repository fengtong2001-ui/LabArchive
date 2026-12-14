#!/usr/bin/env python3
"""Offline documentation checks. Does not run any application or edit its source."""
import argparse
import csv
import hashlib
import json
import re
from datetime import date
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
STATES = {"READY", "ACTIVE", "TODO", "BLOCKED", "REVIEW", "DONE"}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def file_ok(s):
    f = (HERE / s).resolve()
    return HERE in f.parents and f.is_file() and f.stat().st_size > 0


def validate(data, catalog):
    require(data["schema"] == 1, "unknown schema")
    date.fromisoformat(data["updated"])
    require(file_ok(data["handoff"]), "missing handoff")
    rows = data["tasks"]
    ids = {r["id"]: r for r in rows}
    require(len(ids) == len(rows) and ids, "empty or duplicate IDs")
    for t in rows:
        k, state = t["id"], t["state"]
        require(re.fullmatch(r"[A-Z][A-Z0-9-]*", k), k + " invalid ID")
        require(state in STATES, k + " invalid state")
        for f in ("phase", "title", "role", "scope", "accept", "resume"):
            require(t[f].strip(), k + " missing " + f)
        deps = t["depends"]
        require(isinstance(deps, list) and len(set(deps)) == len(deps)
                and all(d in ids for d in deps), k + " invalid dependency")
        if state in {"ACTIVE", "REVIEW", "DONE"}:
            require(t["owner"].strip(), k + " owner required")
        if state == "BLOCKED":
            require(t["blocker"].strip(), k + " blocker required")
        else:
            require(not t["blocker"], k + " stale blocker")
        require(isinstance(t["evidence"], list), k + " evidence list required")
        for path in t["evidence"]:
            require(path.startswith("evidence/") and ".." not in Path(path).parts
                    and file_ok(path), k + " missing evidence " + path)
        if state in {"DONE", "REVIEW"}:
            require(t["evidence"], k + " evidence required")
        if state == "DONE":
            require(t["reviewer"].strip(), k + " reviewer required")
    seen = set()

    def visit(k, stack):
        require(k not in stack, "cycle: " + " -> ".join(stack + [k]))
        if k not in seen:
            for d in ids[k]["depends"]:
                visit(d, stack + [k])
            seen.add(k)

    def ready(t):
        return all(ids[k]["state"] == "DONE" for k in t["depends"])

    for k in ids:
        visit(k, [])
    for t in rows:
        if t["state"] not in {"TODO", "BLOCKED"}:
            require(ready(t), t["id"] + " unmet prerequisites")
    actionable = [t for t in rows if t["state"] not in {"DONE", "BLOCKED"} and ready(t)]
    current = data["current"]
    if all(t["state"] == "DONE" for t in rows):
        require(current is None, "clear current when complete")
    else:
        require(current in ids, "invalid current")
        require(ids[current] in actionable or
                (not actionable and ids[current]["state"] == "BLOCKED"),
                "current item is not actionable")
    cases = list(csv.DictReader(catalog.splitlines(), delimiter="\t"))
    require(len({c["ID"] for c in cases}) == len(cases), "duplicate case")
    require(set(c["模块"] for c in cases) == set("ABCDEFGHIJK"), "missing module")
    for c in cases:
        require(all(x and x.strip() for x in c.values()) and None not in c, "invalid case")
        require(c["交付任务"] in ids and c["优先级"] in {"P0", "P1", "P2"},
                c["ID"] + " invalid task/priority")
        require(c["ID"].startswith(c["模块"]), c["ID"] + " module mismatch")
    for profile in {"Excel", "WPS", "Prism", "ImageJ", "Fiji", "Origin", "Word",
                    "PowerPoint", "FlowJo", "SPSS", "EndNote", "Zotero", "Illustrator"}:
        require(any(c["参考配置"] == profile and c["优先级"] == "P0" for c in cases),
                profile + " missing core scenarios")
    return ids, actionable, cases


def render(data, ids, actionable, cases):
    t = ids.get(data["current"])
    done = sum(r["state"] == "DONE" for r in ids.values())
    lines = ["# 实验档案工作台交接看板", "",
             "由 check.py 生成，修改 tasks.json 后运行 --sync。", "",
             f'更新于 {data["updated"]}。工程任务已验收 {done}/{len(ids)}。'
             f'对标目录含 {len(cases)} 条，不表示通过数量。', "",
             f'[最新交接]({data["handoff"]})　[规划书](PLAN.md)　[初次复验](evidence/README.md)　[任务原表](tasks.json)', ""]
    if t:
        lines.extend([f'## 当前 {t["phase"]} / {t["id"]}　{t["title"]}', "",
                      f'状态 {t["state"]}　职责 {t["role"]}　负责人 {t["owner"] or "待领取"}', "",
                      "下一步　" + t["resume"], "", "范围　" + t["scope"], "",
                      "通过条件　" + t["accept"], ""])
        if t["blocker"]:
            lines.extend(["阻塞　" + t["blocker"], ""])
        other = [r["id"] for r in actionable if r != t]
        successors = [r["id"] for r in ids.values() if t["id"] in r["depends"]]
        lines.extend(["其他可推进项　" + ("、".join(other) or "暂无"), "",
                      "直接后续项（仍需核对全部依赖）　" + ("、".join(successors) or "无"), ""])
    else:
        lines.extend(["计划内任务已关闭，请核对范围与发布证据。", ""])
    lines.extend(["## 全部任务", "", "| 阶段 | 任务 | 工作 | 前置 | 状态 | 负责或阻塞 |",
                  "|---|---|---|---|---|---|"])
    for r in ids.values():
        cells = [r["phase"], r["id"], r["title"], ", ".join(r["depends"]) or "无",
                 r["state"], r["blocker"] or r["owner"] or r["role"]]
        lines.append("| " + " | ".join(c.replace("|", "/").replace("\n", " ") for c in cells) + " |")
    lines.extend(["", "## 交付和复验条件", ""])
    for r in ids.values():
        lines.extend([f'### {r["id"]}　{r["title"]}', "", r["accept"], "",
                      "接续动作　" + r["resume"], "", "范围　" + r["scope"], ""])
        if r["evidence"]:
            lines.extend(["　".join(f'[{p}]({p})' for p in r["evidence"]), ""])
    return "\n".join(lines)


def check_snapshot():
    paths = json.loads((HERE / "evidence/baseline.json").read_text(encoding="utf-8"))
    require(paths, "empty manifest")
    bad = []
    for key, val in paths.items():
        f = (ROOT / key).resolve()
        require(ROOT in f.parents, "outside repository")
        if not f.is_file() or hashlib.sha256(f.read_bytes()).hexdigest() != val:
            bad.append(key)
    require(not bad, "changed/missing since initial inspection: " + ", ".join(bad))
    print("BASELINE MATCH", len(paths), "listed files (additions not checked)")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--sync", action="store_true")
    parser.add_argument("--baseline", action="store_true")
    args = parser.parse_args()
    data = json.loads((HERE / "tasks.json").read_text(encoding="utf-8"))
    ids, actionable, cases = validate(data, (HERE / "catalog.tsv").read_text(encoding="utf-8-sig"))
    result = render(data, ids, actionable, cases)
    page = HERE / "STATUS.md"
    if args.sync:
        tmp = page.with_suffix(".md.tmp")
        tmp.write_text(result, encoding="utf-8")
        tmp.replace(page)
    require(page.is_file() and page.read_text(encoding="utf-8") == result, "STATUS.md stale: run --sync")
    print("OK", len(ids), "tasks,", len(cases), "cases, current", data["current"])
    if args.baseline:
        check_snapshot()


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, TypeError, OSError, AttributeError) as err:
        raise SystemExit("CHECK FAILED: " + str(err))
