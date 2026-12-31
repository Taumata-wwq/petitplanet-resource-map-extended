"""Update check, patch download and staging for the local launcher."""
import hashlib
import json
import os
import re
import shutil
import subprocess
import tempfile
import threading
import time
import zipfile

import capture_diagnostics as diag

UPDATE_REPO = os.environ.get("PP_UPDATE_REPO", "Taumata-wwq/petitplanet-resource-map-extended").strip("/")
UPDATE_API_BASE = os.environ.get("PP_UPDATE_API_BASE", "https://api.github.com").rstrip("/")

HERE = os.path.dirname(os.path.abspath(__file__))
STATE = os.path.join(HERE, "state")
UPDATE_DIR = os.path.join(STATE, "update")
STAGING_DIR = os.path.join(UPDATE_DIR, "staging")
PATCH_PATH = os.path.join(UPDATE_DIR, "patch.zip")
MANIFEST_PATH = os.path.join(UPDATE_DIR, "manifest.json")

# Static catalog files that may be refreshed by an update package. Personal
# runtime files (settings, logs, snapshots, terrain cache, ...) are never
# overwritten by the updater.
STATIC_STATE_FILES = {
    "blueprint_catalog.json",
    "codex_catalog.json",
    "collection_catalog.json",
    "design_cards.json",
    "gelian_prices.json",
    "habitat_catalog.json",
    "museum_catalog.json",
    "quality_by_config.json",
    "quality_by_name.json",
    "recipe_catalog.json",
    "schema-audit.json",
    "schema-types.json.gz",
    "terrain_names.json",
}
META_FILES = {"update-manifest.json", "update_manifest.json"}
KNOWN_TOP_DIRS = {"state", "runtime", "icons", "map-assets", "docs", "launcher-src"}
MAX_FILE_BYTES = 200 * 1024 * 1024
MAX_TOTAL_BYTES = 450 * 1024 * 1024
CACHE_SECONDS = 300

_cache_lock = threading.Lock()
_cache = {"at": 0.0, "data": None}
_prepare_lock = threading.Lock()


class UpdateError(Exception):
    pass


def current_version():
    return diag.APP_VERSION


def _normalize_tag(tag):
    s = str(tag or "").strip()
    if s.lower().startswith("v"):
        s = s[1:]
    return s


def _version_key(tag):
    s = _normalize_tag(tag)
    m = re.match(r"^(\d+(?:\.\d+)*)(?:[-._](.+))?$", s)
    if not m:
        return None
    base = tuple(int(x) for x in m.group(1).split("."))
    suffix = []
    for part in re.split(r"[.\-_]", m.group(2) or ""):
        if not part:
            continue
        suffix.append((0, int(part)) if part.isdigit() else (1, part.lower()))
    return base, tuple(suffix)


def _is_newer(latest, current):
    lk = _version_key(latest)
    ck = _version_key(current)
    if lk is None or ck is None:
        return False
    return lk > ck


def _curl_path():
    windir = os.environ.get("SystemRoot") or os.environ.get("WINDIR") or r"C:\Windows"
    system_curl = os.path.join(windir, "System32", "curl.exe")
    if os.path.isfile(system_curl):
        return system_curl
    found = shutil.which("curl.exe") or shutil.which("curl")
    if found:
        return found
    raise UpdateError("系统缺少 curl，无法检查更新")


def _run_curl(args, timeout):
    curl = _curl_path()
    kwargs = {
        "stdout": subprocess.PIPE,
        "stderr": subprocess.PIPE,
        "timeout": timeout,
    }
    if os.name == "nt":
        kwargs["creationflags"] = getattr(subprocess, "CREATE_NO_WINDOW", 0)
    try:
        proc = subprocess.run([curl] + list(args), **kwargs)
    except subprocess.TimeoutExpired:
        raise UpdateError("连接更新服务器超时，请稍后重试")
    except OSError as exc:
        raise UpdateError("无法运行下载组件：" + str(exc))
    err = proc.stderr.decode("utf-8", "replace").strip() if proc.stderr else ""
    return proc.returncode, err


def _curl_json(url, timeout=20):
    fd, path = tempfile.mkstemp(prefix="pp-update-", suffix=".json")
    os.close(fd)
    try:
        rc, err = _run_curl([
            "-fsSL", "--connect-timeout", "10", "--max-time", str(timeout),
            "-A", "PetitPlanetMap-Updater", "-H", "Accept: application/vnd.github+json",
            url, "-o", path,
        ], timeout + 5)
        if rc != 0:
            detail = err[-180:] if err else ("curl exit " + str(rc))
            raise UpdateError("无法获取更新信息，请检查网络后重试（" + detail + "）")
        try:
            with open(path, encoding="utf-8") as f:
                data = json.load(f)
        except (OSError, ValueError) as exc:
            raise UpdateError("更新服务器返回的数据无效：" + str(exc))
        if not isinstance(data, dict):
            raise UpdateError("更新服务器返回的数据无效")
        return data
    finally:
        try:
            os.remove(path)
        except OSError:
            pass


def _curl_download(url, dest, timeout=300):
    part = dest + ".part"
    try:
        rc, err = _run_curl([
            "-fL", "--connect-timeout", "15", "--max-time", str(timeout),
            "--retry", "2", "--retry-delay", "1",
            "-A", "PetitPlanetMap-Updater", url, "-o", part,
        ], timeout + 10)
        if rc != 0:
            detail = err[-180:] if err else ("curl exit " + str(rc))
            raise UpdateError("下载更新包失败，请检查网络后重试（" + detail + "）")
        if not os.path.isfile(part) or os.path.getsize(part) <= 0:
            raise UpdateError("下载的更新包为空")
        os.replace(part, dest)
    finally:
        if os.path.exists(part):
            try:
                os.remove(part)
            except OSError:
                pass


def _sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(256 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def _fetch_latest_release():
    url = UPDATE_API_BASE + "/repos/" + UPDATE_REPO + "/releases/latest"
    release = _curl_json(url)
    if release.get("message") and not release.get("tag_name"):
        raise UpdateError("获取更新信息失败：" + str(release.get("message")))
    if not release.get("tag_name"):
        raise UpdateError("更新信息缺少版本号")
    return release


def _pick_asset(assets):
    zips = []
    for asset in assets or []:
        if not isinstance(asset, dict):
            continue
        name = str(asset.get("name") or "")
        url = asset.get("browser_download_url") or asset.get("url")
        if not name.lower().endswith(".zip") or not url:
            continue
        zips.append(asset)
    for kind, marker in (("patch", "patch"), ("full", "share")):
        for asset in zips:
            if marker in str(asset.get("name") or "").lower():
                return asset, kind
    if zips:
        return zips[0], "full"
    return None, None


def check_update(force=False):
    now = time.time()
    if not force:
        with _cache_lock:
            if _cache["data"] is not None and now - _cache["at"] < CACHE_SECONDS:
                return dict(_cache["data"])
    release = _fetch_latest_release()
    latest = str(release.get("tag_name") or "").strip()
    current = current_version()
    asset, kind = _pick_asset(release.get("assets"))
    newer = _is_newer(latest, current)
    result = {
        "ok": True,
        "current_version": current,
        "latest_version": latest,
        "has_update": bool(newer),
        "can_install": bool(newer and asset is not None),
        "asset_name": asset.get("name") if asset else None,
        "asset_kind": kind,
        "asset_size": int(asset.get("size") or 0) if asset else 0,
        "release_url": release.get("html_url") or "",
        "release_name": release.get("name") or latest,
        "published_at": release.get("published_at") or "",
        "notes": str(release.get("body") or "")[:2000],
        "checked_at": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
    }
    with _cache_lock:
        _cache["at"] = time.time()
        _cache["data"] = result
    return dict(result)


def _clear_dir(path):
    if os.path.isdir(path):
        shutil.rmtree(path, ignore_errors=True)
    os.makedirs(path, exist_ok=True)


def _extract_patch(zip_path, staging):
    entries = []
    try:
        with zipfile.ZipFile(zip_path) as z:
            seen = set()
            reserved = {"con", "prn", "aux", "nul",
                        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
                        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"}
            for info in z.infolist():
                raw = info.filename.replace("\\", "/")
                if info.is_dir() or raw.endswith("/"):
                    continue
                if ((info.external_attr >> 16) & 0o170000) == 0o120000:
                    continue
                while raw.startswith("./"):
                    raw = raw[2:]
                if not raw or "\x00" in raw or raw.startswith("/"):
                    raise UpdateError("更新包包含非法路径")
                parts = [p for p in raw.split("/") if p not in ("", ".")]
                if not parts or ".." in parts or any(":" in part for part in parts):
                    raise UpdateError("更新包包含非法路径")
                for part in parts:
                    # Windows strips trailing dots/spaces and treats device names
                    # specially, which could redirect a file outside staging.
                    if part != part.rstrip(" .") or part.split(".", 1)[0].lower() in reserved:
                        raise UpdateError("更新包包含非法路径")
                    if any(ord(ch) < 32 or ch in '<>"|?*' for ch in part):
                        raise UpdateError("更新包包含非法路径")
                rel = "/".join(parts)
                key = rel.lower()
                if key in seen:
                    raise UpdateError("更新包包含重复文件")
                seen.add(key)
                entries.append((info, rel))
            if not entries:
                raise UpdateError("更新包为空")
            firsts = {rel.split("/", 1)[0] for _, rel in entries}
            if (len(firsts) == 1 and next(iter(firsts)).lower() not in KNOWN_TOP_DIRS
                    and all("/" in rel for _, rel in entries)):
                prefix = next(iter(firsts)) + "/"
                entries = [(info, rel[len(prefix):]) for info, rel in entries]
            chosen = []
            for info, rel in entries:
                parts = rel.split("/")
                base = parts[-1]
                if rel in META_FILES:
                    continue
                if parts[0].lower() == "state":
                    if parts[0] != "state" or len(parts) != 2 or base not in STATIC_STATE_FILES:
                        continue
                chosen.append((info, rel))
            if not chosen:
                raise UpdateError("更新包中没有可应用的文件")
            total = 0
            files = []
            staging_abs = os.path.abspath(staging)
            for info, rel in chosen:
                if info.file_size > MAX_FILE_BYTES:
                    raise UpdateError("更新包中的文件过大：" + rel)
                total += info.file_size
                if total > MAX_TOTAL_BYTES:
                    raise UpdateError("更新包解压后体积过大")
                dest = os.path.abspath(os.path.join(staging_abs, rel.replace("/", os.sep)))
                if dest != staging_abs and not dest.startswith(staging_abs + os.sep):
                    raise UpdateError("更新包包含非法路径")
                os.makedirs(os.path.dirname(dest), exist_ok=True)
                with z.open(info) as src, open(dest, "wb") as dst:
                    shutil.copyfileobj(src, dst)
                files.append(rel)
            return files
    except zipfile.BadZipFile:
        raise UpdateError("更新包不是有效的压缩文件")


def prepare_update(version=None):
    with _prepare_lock:
        release = _fetch_latest_release()
        latest = str(release.get("tag_name") or "").strip()
        current = current_version()
        if version and _normalize_tag(version) != _normalize_tag(latest):
            raise UpdateError("发现更新版本已变化，请重新检查更新")
        if not _is_newer(latest, current):
            raise UpdateError("当前已是最新版本")
        asset, kind = _pick_asset(release.get("assets"))
        if not asset:
            raise UpdateError("该版本没有可用的更新包")
        url = asset.get("browser_download_url") or asset.get("url")
        if not url:
            raise UpdateError("更新包下载地址无效")
        os.makedirs(UPDATE_DIR, exist_ok=True)
        _clear_dir(STAGING_DIR)
        for stale in (MANIFEST_PATH, PATCH_PATH):
            try:
                if os.path.exists(stale):
                    os.remove(stale)
            except OSError:
                pass
        try:
            _curl_download(url, PATCH_PATH)
            expected_size = int(asset.get("size") or 0)
            if expected_size > 0 and os.path.getsize(PATCH_PATH) != expected_size:
                raise UpdateError("更新包大小与发布信息不一致，请重试")
            digest = str(asset.get("digest") or "").strip().lower()
            sha = _sha256_file(PATCH_PATH)
            if digest.startswith("sha256:") and digest[7:] != sha:
                raise UpdateError("更新包校验失败，请重试")
            files = _extract_patch(PATCH_PATH, STAGING_DIR)
            for rel in files:
                if not os.path.isfile(os.path.join(STAGING_DIR, rel.replace("/", os.sep))):
                    raise UpdateError("更新包暂存文件不完整，请重试")
            manifest = {
                "ok": True,
                "version": latest,
                "current_version": current,
                "asset_name": asset.get("name"),
                "asset_kind": kind,
                "bytes": os.path.getsize(PATCH_PATH),
                "sha256": sha,
                "file_count": len(files),
                "files": files,
                "staged_at": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
            }
            tmp = MANIFEST_PATH + ".tmp"
            with open(tmp, "w", encoding="utf-8") as f:
                json.dump(manifest, f, ensure_ascii=False, indent=1)
            os.replace(tmp, MANIFEST_PATH)
            out = {
                "ok": True,
                "version": latest,
                "current_version": current,
                "asset_name": asset.get("name"),
                "asset_kind": kind,
                "bytes": manifest["bytes"],
                "sha256": sha,
                "file_count": len(files),
                "files": files if len(files) <= 500 else files[:50],
                "manifest": "state/update/manifest.json",
            }
            return out
        except Exception:
            shutil.rmtree(STAGING_DIR, ignore_errors=True)
            for stale in (MANIFEST_PATH, PATCH_PATH):
                try:
                    if os.path.exists(stale):
                        os.remove(stale)
                except OSError:
                    pass
            raise
