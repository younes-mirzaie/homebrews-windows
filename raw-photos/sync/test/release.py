# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
#
# Serves a folder as if it were GitHub's list of releases, with one release that holds the given zip:
# python release.py 0.3.0 RawPhotosSync-Mac.zip
import hashlib, http.server, json, os, sys

version, path = sys.argv[1:]
data = open(path, "rb").read()
name = os.path.basename(path)
listing = json.dumps([{"tag_name": "raw-photos-sync-v" + version, "assets": [{
    "name": name, "browser_download_url": "http://127.0.0.1:9000/" + name,
    "digest": "sha256:" + hashlib.sha256(data).hexdigest()}]}]).encode()


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        body = data if self.path.endswith(name) else listing
        self.send_response(200)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


http.server.ThreadingHTTPServer(("127.0.0.1", 9000), Handler).serve_forever()
