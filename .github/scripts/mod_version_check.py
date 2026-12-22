from __future__ import annotations

import argparse
import concurrent.futures
import datetime as dt
import json
import re
import socket
import sys
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass
from pathlib import Path
from typing import Any

API_ROOT = "https://mods.vintagestory.at/api/mod/"
USER_AGENT = "VSCN-ModVersionCheck/1.0"
VERSION_RE = re.compile(r"^v?(\d+(?:\.\d+)*)(?:[-.]?(dev|pre|rc)[.-]?(\d+(?:\.\d+)*))?(?:\+([0-9A-Za-z.-]+))?$", re.I)


@dataclass(frozen=True)
class Translation:
    project: str
    mod_id: str
    versions: tuple[str, ...]
    latest_translation: str
    contributors: tuple[str, ...]
    builtin: bool


@dataclass(frozen=True)
class ModSiteInfo:
    name: str
    latest_version: str
    homepage: str
    updated: str


def main() -> int:
    parser = argparse.ArgumentParser(description="Compare translated mod IDs with their latest Vintage Story mod-site versions.")
    parser.add_argument("--repo-root", default=".")
    parser.add_argument("--output", required=True)
    parser.add_argument("--timeout", type=int, default=30)
    parser.add_argument("--workers", type=int, default=4)
    args = parser.parse_args()

    root = Path(args.repo_root).resolve()
    translations = scan_translations(root / "projects" / "assets")
    results: dict[str, ModSiteInfo | None] = {}
    errors: dict[str, str] = {}
    with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, args.workers)) as pool:
        pending = {pool.submit(fetch_mod_site_info, item.mod_id, max(1, args.timeout)): item for item in translations}
        for future in concurrent.futures.as_completed(pending):
            item = pending[future]
            try:
                results[item.mod_id.casefold()] = future.result()
            except Exception as exc:  # surfaced in the table and summary
                errors[item.mod_id.casefold()] = str(exc)
                results[item.mod_id.casefold()] = None
                print(f"[warn] {item.mod_id}: {exc}", file=sys.stderr)

    report = render_markdown(translations, results, errors)
    output = Path(args.output)
    if not output.is_absolute():
        output = root / output
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(report, encoding="utf-8")
    print(f"Wrote {output} for {len(translations)} mod IDs")
    return 0


def scan_translations(assets_root: Path) -> list[Translation]:
    found: dict[str, Translation] = {}
    if not assets_root.is_dir():
        raise FileNotFoundError(f"Translation directory not found: {assets_root}")
    for project_dir in sorted((p for p in assets_root.iterdir() if p.is_dir()), key=lambda p: p.name.casefold()):
        candidates: dict[str, list[tuple[str, Path, bool]]] = {}
        for version_dir in (p for p in project_dir.iterdir() if p.is_dir()):
            for mod_dir in (p for p in version_dir.iterdir() if p.is_dir()):
                lang = mod_dir / "lang"
                zh = lang / "zh-cn.json"
                builtin = lang / "builtin"
                if zh.is_file() or builtin.is_file():
                    candidates.setdefault(mod_dir.name, []).append((version_dir.name, mod_dir, builtin.is_file()))
        for mod_id, versions in candidates.items():
            ordered = sorted(versions, key=lambda v: version_key(v[0]))
            contributors: list[str] = []
            for _, mod_dir, _ in ordered:
                readme = mod_dir / "README.txt"
                if not readme.is_file():
                    continue
                for line in readme.read_text(encoding="utf-8-sig").splitlines():
                    name = contributor_name(line)
                    if name and name.casefold() not in {x.casefold() for x in contributors}:
                        contributors.append(name)
            found[mod_id.casefold()] = Translation(
                project=project_dir.name,
                mod_id=mod_id,
                versions=tuple(v[0] for v in ordered),
                latest_translation=ordered[-1][0],
                contributors=tuple(contributors),
                builtin=ordered[-1][2],
            )
    return sorted(found.values(), key=lambda item: item.mod_id.casefold())


def contributor_name(line: str) -> str:
    value = line.strip()
    if not value:
        return ""
    match = re.fullmatch(r"\[([^\[\]]+)\]\(https?://[^\s<>]+\)", value, re.I)
    return (match.group(1) if match else value).strip()


def fetch_mod_site_info(mod_id: str, timeout: int = 30) -> ModSiteInfo | None:
    url = API_ROOT + urllib.parse.quote(mod_id, safe="")
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Accept": "application/json"})
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            payload: Any = json.loads(response.read().decode("utf-8"))
    except (urllib.error.URLError, TimeoutError, socket.timeout) as exc:
        raise RuntimeError(f"query failed: {exc}") from exc
    if not isinstance(payload, dict) or str(payload.get("statuscode", "")) != "200":
        return None
    mod = payload.get("mod")
    if not isinstance(mod, dict):
        return None
    releases = mod.get("releases", [])
    valid = [r for r in releases if isinstance(r, dict) and str(r.get("modversion", "")).strip()]
    if not valid:
        return None
    latest = max(valid, key=lambda item: (parse_datetime(str(item.get("created", ""))), version_key(str(item.get("modversion", "")))))
    alias_value = mod.get("urlalias")
    alias = str(alias_value).strip().strip("/") if alias_value else ""
    official_mod_id = mod.get("modid") or mod_id
    homepage = f"https://mods.vintagestory.at/{alias}" if alias else f"https://mods.vintagestory.at/show/mod/{official_mod_id}"
    updated = str(mod.get("lastreleased") or latest.get("created") or mod.get("lastmodified") or "")
    return ModSiteInfo(str(mod.get("name") or mod_id), str(latest["modversion"]), homepage, updated)


def parse_datetime(value: str) -> dt.datetime:
    if not value:
        return dt.datetime.min.replace(tzinfo=dt.timezone.utc)
    try:
        parsed = dt.datetime.fromisoformat(value.replace("Z", "+00:00"))
        return parsed if parsed.tzinfo else parsed.replace(tzinfo=dt.timezone.utc)
    except ValueError:
        return dt.datetime.min.replace(tzinfo=dt.timezone.utc)


def version_key(value: str) -> tuple[Any, ...]:
    match = VERSION_RE.fullmatch(value.strip())
    if not match:
        return (0, value.casefold())
    numbers = tuple(int(part) for part in match.group(1).split("."))
    stage = (match.group(2) or "").lower()
    stage_order = {"dev": 0, "pre": 1, "rc": 2, "": 3}.get(stage, 0)
    suffix = tuple(int(part) if part.isdigit() else part.casefold() for part in (match.group(3) or "").split("."))
    return (1, numbers, stage_order, suffix)


def render_markdown(translations: list[Translation], results: dict[str, ModSiteInfo | None], errors: dict[str, str] | None = None) -> str:
    errors = errors or {}
    missing = sum(results.get(item.mod_id.casefold()) is None for item in translations)
    lines = [
        "# 模组最新版本检测", "",
        f"- 模组 ID 数量：{len(translations)}",
        f"- 未获取到模组库信息：{missing}",
        f"- 生成时间（UTC）：{dt.datetime.now(dt.timezone.utc).strftime('%Y-%m-%d %H:%M:%S')}", "",
        "| 仓库项目 | 模组库名称 | 模组 ID | 汉化版本 | 模组库最新版本 | 状态 | 汉化贡献者 | 模组库页面 |",
        "| --- | --- | --- | --- | --- | --- | --- | --- |",
    ]
    for item in translations:
        info = results.get(item.mod_id.casefold())
        if info is None:
            latest = "未获取"
            status = "查询失败" if item.mod_id.casefold() in errors else "模组库无记录"
            homepage = "—"
        else:
            latest = info.latest_version
            status = "作者内置" if item.builtin else ("需更新" if version_key(item.latest_translation) < version_key(latest) else "已覆盖")
            homepage = f"[打开]({safe_url(info.homepage)})"
            official_name = escape_cell(info.name)
        versions = "<br>".join(escape_cell(value) for value in item.versions)
        contributors = "<br>".join(escape_cell(value) for value in item.contributors) or "未记录"
        lines.append(f"| {escape_cell(item.project)} | {official_name} | `{escape_cell(item.mod_id)}` | {versions} | {escape_cell(latest)} | {escape_cell(status)} | {contributors} | {homepage} |")
    lines.append("")
    return "\n".join(lines)


def safe_url(value: str) -> str:
    return value.replace("(", "%28").replace(")", "%29")


def escape_cell(value: str) -> str:
    return str(value).replace("|", "\\|").replace("\r", " ").replace("\n", " ").strip()


if __name__ == "__main__":
    raise SystemExit(main())
