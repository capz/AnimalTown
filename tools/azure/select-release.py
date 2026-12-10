#!/usr/bin/env python3
"""Select a published backend from a passing main build, only in the test window."""
import datetime as dt
import json
import os
import re
import subprocess
from zoneinfo import ZoneInfo

REPOSITORY = "capz/AnimalTown"


def window_open(now=None):
    now = now or dt.datetime.now(dt.timezone.utc)
    hour = now.astimezone(ZoneInfo("Europe/Amsterdam")).hour
    return hour >= 21 or hour < 2


def api(path):
    result = subprocess.run(["gh", "api", f"repos/{REPOSITORY}/{path}"],
                            check=True, capture_output=True, text=True)
    return json.loads(result.stdout)


def select_release(runs, releases):
    # Use run_number, not updated_at: rerunning an old build must not downgrade.
    candidates = sorted((r for r in runs if r.get("conclusion") == "success"
                         and r.get("status") == "completed" and r.get("event") in ("push", "workflow_dispatch")
                         and r.get("head_branch") == "main"
                         and r.get("repository", {}).get("full_name") == REPOSITORY),
                        key=lambda r: r["run_number"], reverse=True)
    for run in candidates:
        commit = run["head_sha"]
        if not re.fullmatch(r"[0-9a-f]{40}", commit):
            continue
        for release in releases:
            tag = release.get("tag_name", "")
            if (release.get("draft") or release.get("prerelease")
                    or not re.fullmatch(r"v\d+\.\d+\.\d+", tag)
                    or release.get("target_commitish") != commit):
                continue
            version = tag[1:]
            name = f"AnimalTown-server-{version}.zip"
            assets = [a for a in release.get("assets", []) if a.get("name") == name]
            if len(assets) != 1:
                continue
            asset = assets[0]
            digest = asset.get("digest") or ""
            expected_url = f"https://github.com/{REPOSITORY}/releases/download/{tag}/{name}"
            if (not re.fullmatch(r"sha256:[0-9a-f]{64}", digest)
                    or asset.get("browser_download_url") != expected_url):
                continue
            return {"commit": commit, "version": version, "asset_url": expected_url,
                    "digest": digest.removeprefix("sha256:"), "run_url": run["html_url"]}
    return None


def main():
    output = {"ready": "false"}
    if not window_open():
        message = "Queued until the 21:00–02:00 Europe/Amsterdam test window."
    else:
        runs = []
        # GitHub's status-filtered list can lag behind completed runs. Check each run's conclusion below.
        for page in range(1, 4):
            batch = api(f"actions/workflows/releases.yml/runs?branch=main&per_page=100&page={page}")["workflow_runs"]
            runs.extend(batch)
            if len(batch) < 100:
                break
        releases = []
        for page in range(1, 11):
            batch = api(f"releases?per_page=100&page={page}")
            releases.extend(batch)
            if len(batch) < 100:
                break
        selected = select_release(runs, releases)
        if selected:
            output.update(selected, ready="true")
            message = f"Selected {selected['version']} ({selected['commit']}) from {selected['run_url']}."
        else:
            message = "No published main release with a successful build and verified server digest is available."
    print(message)
    with open(os.environ["GITHUB_OUTPUT"], "a") as stream:
        for key, value in output.items():
            stream.write(f"{key}={value}\n")
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as stream:
        stream.write(message + "\n")


if __name__ == "__main__":
    main()
