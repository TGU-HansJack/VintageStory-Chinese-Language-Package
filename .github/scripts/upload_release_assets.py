"""Upload release ZIPs under their original names when GitHub preserves them."""
import json
import os
from pathlib import Path
import sys
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import Request, urlopen


def upload_asset(upload_url, path, fallback, token):
    original = path.name
    size = path.stat().st_size
    headers = {"Authorization": f"Bearer {token}", "User-Agent": "vscn-release"}

    def upload(name):
        query = urlencode({"name": name, "label": original})
        with path.open("rb") as content:
            request = Request(f"{upload_url}?{query}", data=content, method="POST",
                              headers={**headers, "Content-Type": "application/zip", "Content-Length": str(size)})
            with urlopen(request, timeout=120) as response:
                return json.load(response)

    try:
        asset = upload(original)
    except HTTPError as error:
        if error.code != 422:
            raise
        with error:
            errors = json.load(error).get("errors", [])
        if not any(isinstance(item, dict) and item.get("field") == "name" for item in errors):
            raise
        asset = upload(fallback)

    # Both Chinese names can normalize to the same basename. Free it before the next upload.
    if asset["name"] not in (original, fallback):
        request = Request(asset["url"], method="PATCH",
                          data=json.dumps({"name": fallback, "label": original}).encode(),
                          headers={**headers, "Content-Type": "application/json"})
        with urlopen(request, timeout=30) as response:
            asset = json.load(response)
    if (asset["name"] not in (original, fallback) or asset["label"] != original
            or asset["state"] != "uploaded" or asset["size"] != size):
        raise RuntimeError(f"Unexpected GitHub asset metadata for {original}")
    return asset["name"]


def main(release_id):
    repository = os.environ["GITHUB_REPOSITORY"]
    version = os.environ["VERSION"]
    upload_url = f"https://uploads.github.com/repos/{repository}/releases/{release_id}/assets"
    for name, mod_id in (("中文社区汉化包", "vscnlangpack"), ("中文社区汉化包自动更新器", "vscnlangpackupdater")):
        path = Path("build") / f"{name}-{version}.zip"
        stored_name = upload_asset(upload_url, path, f"{mod_id}-{version}.zip", os.environ["GITHUB_TOKEN"])
        print(f"{path.name} -> {stored_name}")


if __name__ == "__main__":
    main(int(sys.argv[1]))
