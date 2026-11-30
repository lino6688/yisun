"""检查更新的本地桩：返回一个比当前版本高的 tag，用来验收「发现新版本」的界面态。"""
import json, sys
from http.server import BaseHTTPRequestHandler, HTTPServer

TAG = sys.argv[2] if len(sys.argv) > 2 else "v9.9.9"
PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 18099

class H(BaseHTTPRequestHandler):
    def do_GET(self):
        body = json.dumps({"tag_name": TAG, "name": "stub", "draft": False, "prerelease": False}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)
    def log_message(self, *a):
        pass

HTTPServer(("127.0.0.1", PORT), H).serve_forever()
