import importlib.util
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from urllib.error import HTTPError
from urllib.parse import parse_qs, urlsplit


SCRIPT = Path(__file__).resolve().parents[2] / ".github/scripts/upload_release_assets.py"
spec = importlib.util.spec_from_file_location("upload_release_assets", SCRIPT)
upload = importlib.util.module_from_spec(spec)
spec.loader.exec_module(upload)


class UploadReleaseAssetsTests(unittest.TestCase):
    upload_url = "https://uploads.github.com/repos/owner/repo/releases/123/assets"
    asset_url = "https://api.github.com/repos/owner/repo/releases/assets/456"
    fallback = "vscnlangpack-1.0.0.zip"

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name) / "中文社区汉化包-1.0.0.zip"
        self.path.write_bytes(b"package bytes")

    def response(self, name):
        asset = {"name": name, "label": self.path.name, "state": "uploaded",
                 "size": self.path.stat().st_size, "url": self.asset_url}
        return io.BytesIO(json.dumps(asset).encode())

    def run_upload(self, handle):
        with patch.object(upload, "urlopen", side_effect=handle):
            return upload.upload_asset(self.upload_url, self.path, self.fallback, "test-token")

    def test_preserves_chinese_filename_when_github_accepts_it(self):
        def handle(request, timeout):
            self.assertEqual("POST", request.get_method())
            query = parse_qs(urlsplit(request.full_url).query)
            self.assertEqual({"name": [self.path.name], "label": [self.path.name]}, query)
            self.assertEqual(self.path.read_bytes(), request.data.read())
            return self.response(self.path.name)

        self.assertEqual(self.path.name, self.run_upload(handle))

    def test_normalized_filename_is_renamed_in_place_and_keeps_chinese_label(self):
        def handle(request, timeout):
            if request.get_method() == "POST":
                return self.response("1.0.0.zip")
            self.assertEqual("PATCH", request.get_method())
            self.assertEqual(self.asset_url, request.full_url)
            self.assertEqual({"name": self.fallback, "label": self.path.name}, json.loads(request.data))
            return self.response(self.fallback)

        self.assertEqual(self.fallback, self.run_upload(handle))

    def test_retries_only_name_validation_errors(self):
        for field in ("name", "label"):
            with self.subTest(field=field):
                names = []

                def handle(request, timeout):
                    name = parse_qs(urlsplit(request.full_url).query)["name"][0]
                    names.append(name)
                    if name == self.path.name:
                        response = io.BytesIO(json.dumps({"errors": [{"field": field, "code": "invalid"}]}).encode())
                        raise HTTPError(request.full_url, 422, "Validation Failed", {}, response)
                    return self.response(name)

                if field == "name":
                    self.assertEqual(self.fallback, self.run_upload(handle))
                    self.assertEqual([self.path.name, self.fallback], names)
                else:
                    with self.assertRaises(HTTPError):
                        self.run_upload(handle)
                    self.assertEqual([self.path.name], names)
