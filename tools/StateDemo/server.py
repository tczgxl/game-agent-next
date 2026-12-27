"""Local simulated game window and a read-only v1 state endpoint. Python 3.11+."""
import argparse
import http.client
import json
import os
from pathlib import Path
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

HOST = "127.0.0.1"
PORT = 40201
TITLE = "星港演练"
PROCESS = Path(sys.executable).stem


class Demo(ThreadingHTTPServer):
    allow_reuse_address = False
    oxygen = 65

    def get_request(self):
        sock, addr = super().get_request()
        sock.settimeout(1)
        return sock, addr


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass  # Do not persist requests.

    def do_GET(self):
        if self.path != "/v1/state":
            return self.send_error(404)
        if (self.headers.get_all("Host") != [f"{HOST}:{self.server.server_port}"]
                or self.headers.get_all("X-Xunji-Client") != ["1"]
                or "Origin" in self.headers or "Sec-Fetch-Site" in self.headers):
            return self.send_error(403)
        state = {"version": 1, "pid": os.getpid(), "process": PROCESS,
                 "timestampMs": time.time_ns() // 1_000_000,
                 "scene": TITLE, "location": "停机坪", "mode": "训练",
                 "health": 80, "oxygen": self.server.oxygen}
        body = json.dumps(state, ensure_ascii=False).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


def self_test(server):
    def get(path="/v1/state", **headers):
        conn = http.client.HTTPConnection(HOST, server.server_port, timeout=2)
        try:
            conn.request("GET", path, headers=headers)
            response = conn.getresponse()
            return response.status, response.getheader("Content-Type"), response.read(8193)
        finally:
            conn.close()

    client = {"X-Xunji-Client": "1"}
    if (get()[0] != 403 or get(Origin="null", **client)[0] != 403
            or get(Host="example.invalid", **client)[0] != 403
            or get("/unknown", **client)[0] != 404):
        raise RuntimeError("Request filtering failed")
    for oxygen in (65, 25):
        server.oxygen = oxygen
        start = time.time_ns() // 1_000_000
        status, kind, data = get(**client)
        state = json.loads(data)
        if (status != 200 or kind.split(";")[0] != "application/json" or len(data) > 8192
                or state["pid"] != os.getpid() or state["process"] != PROCESS
                or state["timestampMs"] < start or state["version"] != 1
                or state["scene"] != TITLE or state["oxygen"] != oxygen):
            raise RuntimeError("Invalid state")
    print("PASS - local simulated state, PID, timestamp, oxygen and request filters")


def show(server):
    import tkinter as tk
    root = tk.Tk()
    root.title(TITLE)
    root.geometry("540x370")
    root.configure(bg="#132432")
    root.resizable(False, False)

    def label(text, size, color, top):
        item = tk.Label(root, text=text, font=("Microsoft YaHei UI", size),
                        bg="#132432", fg=color, anchor="w")
        item.pack(fill="x", padx=34, pady=(top, 0))
        return item

    label("星港演练    /    本机模拟", 19, "#FFFFFF", 26)
    label(f"训练  ·  停机坪     {PROCESS}  ·  PID {os.getpid()}", 11, "#B9CADA", 9)
    level = label("", 21, "#82E1CC", 25)

    def toggle():
        server.oxygen = 90 - server.oxygen

    tk.Button(root, text="切换氧气", command=toggle, font=("Microsoft YaHei UI", 12),
              bg="#90E2C7", fg="#132432", relief="flat", padx=22, pady=6).pack(
                  anchor="w", padx=36, pady=(18, 0))
    label("寻迹中连接此窗口，输入「游戏状态」。关闭窗口即可停止。", 10, "#B9CADA", 26)
    clock = label("", 10, "#93B2C9", 6)

    def redraw():
        level.configure(text=f"生命  80%     氧气  {server.oxygen}%")
        clock.configure(text=f"{HOST}:{PORT}    ·    {time.strftime('%H:%M:%S')}.{time.time_ns() // 100_000_000 % 10}")
        root.after(200, redraw)

    redraw()
    root.mainloop()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--self-test", action="store_true", help="Check the endpoint without a GUI")
    args = parser.parse_args()
    try:
        server = Demo((HOST, 0 if args.self_test else PORT), Handler)
    except OSError as exc:
        raise SystemExit(f"Cannot bind local endpoint: {exc}") from None
    with server:
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            (self_test if args.self_test else show)(server)
        finally:
            server.shutdown()
            worker.join()


if __name__ == "__main__":
    main()
