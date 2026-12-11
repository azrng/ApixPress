"""ApixPress 自动更新本地 E2E 假发布站点。

用途：在没有真实 GitHub Release 的情况下，完整验证「启动后台下载 → 登记待安装 →
下次启动覆盖安装目录并自动重启」的二段式更新链。

它同时提供三样东西（全部走同一个 HTTP 端口）：
  1. GET /versions.json                 —— 更新清单，Version 取自命令行给定的新版本号
  2. GET /package.zip                   —— 更新包，内容就是 --new-app-dir 目录的打包结果
  3. 静态服务：其余路径按 --new-app-dir 直接返回文件，便于手动核对内容

用法（在仓库根目录）：
    python tools/update-e2e/serve.py --version 99.0.0.1 --new-app-dir C:\\temp\\e2e-new
清单地址即 http://127.0.0.1:8765/versions.json
"""

from __future__ import annotations

import argparse
import hashlib
import io
import json
import os
import socket
import zipfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

_state: dict = {}


def build_package(source_dir: str) -> bytes:
    """把新版本目录打成 zip（条目名相对该目录根），robocopy 覆盖安装目录时按此结构落地。"""
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as archive:
        for root, _dirs, files in os.walk(source_dir):
            for name in files:
                full = os.path.join(root, name)
                arcname = os.path.relpath(full, source_dir).replace("\\", "/")
                archive.write(full, arcname)
    return buffer.getvalue()


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):  # noqa: A002 - 保持默认签名
        print(f"[serve] {self.address_string()} {fmt % args}")

    def _send(self, body: bytes, content_type: str) -> None:
        self.send_response(200)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        # 必须给 Content-Length：客户端据此计算下载进度，缺失时进度条会退化为不确定态
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self) -> None:  # noqa: N802 - BaseHTTPRequestHandler 约定
        path = self.path.split("?", 1)[0]
        if path == "/versions.json":
            self._send(_state["manifest"], "application/json")
            return
        if path == "/package.zip":
            self._send(_state["package"], "application/zip")
            return
        self.send_error(404)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", required=True, help="清单里声明的新版本号，必须高于当前程序版本")
    parser.add_argument("--new-app-dir", required=True, help="新版本目录，会被打包成更新包")
    parser.add_argument("--port", type=int, default=8765)
    args = parser.parse_args()

    source = os.path.abspath(args.new_app_dir)
    package = build_package(source)
    manifest = json.dumps(
        [{
            "PacketName": "ApixPress-selfcontained-win-x64",
            "Hash": hashlib.sha256(package).hexdigest(),
            "Version": args.version,
            "Url": f"http://127.0.0.1:{args.port}/package.zip",
            "PubTime": "2026-01-01T00:00:00Z",
        }],
        ensure_ascii=False,
    ).encode("utf-8")

    _state["package"] = package
    _state["manifest"] = manifest

    with socket.socket() as probe:  # 端口占用早失败，别让请求打到一个陌生服务上
        probe.bind(("127.0.0.1", args.port))
        probe.listen(1)

    print(f"[serve] 清单 http://127.0.0.1:{args.port}/versions.json")
    print(f"[serve] 更新包 http://127.0.0.1:{args.port}/package.zip（{len(package) / 1048576:.1f} MB，{args.version}）")
    ThreadingHTTPServer(("127.0.0.1", args.port), Handler).serve_forever()


if __name__ == "__main__":
    main()
