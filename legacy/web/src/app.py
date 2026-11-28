"""Wire Mess: a live map of what's plugged into this PC.

Starts usb-watch.ps1 in the background, serves the map at http://localhost:8765,
pushes a fresh state to the page whenever a device is plugged or unplugged, and
opens the map in its own app window (Microsoft Edge app mode). Closing that
window stops everything. Your cable layout is saved in %APPDATA%\\Wire Mess.

    python src/app.py                 run from source, opens the app window
    python src/app.py --no-window     serve only (open http://localhost:8765 yourself)
"""
import json
import os
import shutil
import subprocess
import sys
import threading
import time
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

APP = "Wire Mess"
PORT = 8765
URL = f"http://localhost:{PORT}/"
FROZEN = getattr(sys, "frozen", False)
RES = getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(__file__)))
DATA = os.path.join(os.environ.get("APPDATA") or os.path.expanduser("~"), APP)
LAYOUT = os.path.join(DATA, "layout.json")
PROFILE = os.path.join(DATA, "window")
ALLOWED_HOSTS = {f"localhost:{PORT}", f"127.0.0.1:{PORT}"}
NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)
EMPTY_SNAPSHOT = '{"ver":0,"time":null,"data":null}'

os.makedirs(DATA, exist_ok=True)
if sys.stdout is None or sys.stderr is None:  # windowed exe: no console, so log to a file
    sys.stdout = sys.stderr = open(os.path.join(DATA, "wire-mess.log"), "a", encoding="utf-8", buffering=1)

state = {"data": None, "ver": 0, "time": None, "error": None}
cond = threading.Condition()
watcher_proc = None
stopping = threading.Event()


def log(*parts):
    print(time.strftime("%Y-%m-%d %H:%M:%S"), *parts, flush=True)


def watcher():
    global watcher_proc
    exe = shutil.which("pwsh") or shutil.which("powershell") or "powershell.exe"
    script = os.path.join(RES, "usb-watch.ps1")
    while not stopping.is_set():
        try:
            watcher_proc = subprocess.Popen(
                [exe, "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script],
                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, stdin=subprocess.DEVNULL,
                text=True, encoding="utf-8", creationflags=NO_WINDOW)
            for line in watcher_proc.stdout:
                line = line.strip().lstrip("﻿")
                if not line.startswith("{"):
                    continue
                try:
                    data = json.loads(line)
                except ValueError:
                    continue
                with cond:
                    state.update(data=data, ver=state["ver"] + 1, time=time.strftime("%Y-%m-%dT%H:%M:%S"), error=None)
                    cond.notify_all()
                log("state updated:", len(data.get("usb", [])), "USB connections")
            watcher_proc.wait()
            state["error"] = f"watcher exited with code {watcher_proc.returncode}"
        except Exception as exc:  # keep going and retry
            state["error"] = str(exc)
        if not stopping.is_set():
            log("watcher stopped, restarting in 3 s:", state["error"])
            stopping.wait(3)


def payload():
    return json.dumps({"ver": state["ver"], "time": state["time"], "error": state["error"], "data": state["data"]})


def page_bytes():
    with open(os.path.join(RES, "page.html"), encoding="utf-8") as f:
        return f.read().replace("%%SNAPSHOT%%", EMPTY_SNAPSHOT).encode("utf-8")


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def _ok_host(self):
        if self.headers.get("Host", "") not in ALLOWED_HOSTS:  # blocks DNS-rebinding pages
            self.send_error(403)
            return False
        return True

    def _send(self, code, body, ctype):
        data = body if isinstance(body, bytes) else body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if not self._ok_host():
            return
        path = self.path.split("?")[0]
        if path in ("/", "/index.html"):
            self._send(200, page_bytes(), "text/html; charset=utf-8")
        elif path == "/api/state":
            self._send(200, payload(), "application/json")
        elif path == "/api/layout":
            body = "{}"
            if os.path.exists(LAYOUT):
                with open(LAYOUT, encoding="utf-8") as f:
                    body = f.read()
            self._send(200, body, "application/json")
        elif path == "/api/events":
            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            last = -1
            try:
                while not stopping.is_set():
                    with cond:
                        cond.wait_for(lambda: state["ver"] != last or stopping.is_set(), timeout=15)
                        changed = state["ver"] != last
                        last = state["ver"]
                        msg = f"data: {payload()}\n\n" if changed else ": ping\n\n"
                    self.wfile.write(msg.encode("utf-8"))
                    self.wfile.flush()
            except OSError:
                return
        else:
            self.send_error(404)

    def do_POST(self):
        if not self._ok_host():
            return
        if self.path != "/api/layout":
            self.send_error(404)
            return
        origin = self.headers.get("Origin")
        if origin and origin.split("//")[-1] not in ALLOWED_HOSTS:
            self.send_error(403)
            return
        n = int(self.headers.get("Content-Length", "0"))
        if n <= 0 or n > 1_000_000:
            self.send_error(413)
            return
        raw = self.rfile.read(n)
        try:
            json.loads(raw)
        except ValueError:
            self.send_error(400)
            return
        tmp = LAYOUT + ".tmp"
        with open(tmp, "wb") as f:
            f.write(raw)
        os.replace(tmp, LAYOUT)
        self._send(200, '{"saved":true}', "application/json")


def find_edge():
    for base in (os.environ.get("ProgramFiles(x86)"), os.environ.get("ProgramFiles"), os.environ.get("LOCALAPPDATA")):
        if base:
            p = os.path.join(base, "Microsoft", "Edge", "Application", "msedge.exe")
            if os.path.exists(p):
                return p
    return shutil.which("msedge")


def open_window():
    """Open the map as an app window. Returns the Popen, or None if it fell back to the default browser."""
    edge = find_edge()
    if not edge:
        webbrowser.open(URL)
        return None
    return subprocess.Popen([edge, f"--app={URL}", f"--user-data-dir={PROFILE}", "--window-size=1520,1040",
                             "--no-first-run", "--no-default-browser-check"], creationflags=NO_WINDOW)


def profile_in_use():
    """True while any Edge process is using this app's own browser profile."""
    ps = shutil.which("powershell") or "powershell.exe"
    cmd = ("@(Get-CimInstance Win32_Process -Filter \"Name='msedge.exe'\" | "
           f"Where-Object {{ $_.CommandLine -like '*{PROFILE}*' }}).Count")
    try:
        out = subprocess.run([ps, "-NoProfile", "-Command", cmd], capture_output=True, text=True,
                             timeout=20, creationflags=NO_WINDOW).stdout.strip()
        return int(out or "0") > 0
    except (OSError, ValueError, subprocess.SubprocessError):
        return False


def wait_for_window(proc):
    started = time.time()
    proc.wait()
    if time.time() - started < 8:  # Edge handed the window to an instance that was already open
        while profile_in_use():
            time.sleep(5)


def main():
    show_window = "--no-window" not in sys.argv
    try:
        server = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    except OSError:
        log("already running; opening another window")
        if show_window:
            open_window()
        return
    server.daemon_threads = True
    threading.Thread(target=watcher, daemon=True).start()
    threading.Thread(target=server.serve_forever, daemon=True).start()
    log(f"{APP} running at {URL}")
    try:
        proc = open_window() if show_window else None
        if proc:
            wait_for_window(proc)
            log("app window closed; stopping")
        else:
            while True:  # no app window to track: run until stopped
                time.sleep(3600)
    except KeyboardInterrupt:
        pass
    finally:
        stopping.set()
        with cond:
            cond.notify_all()
        if watcher_proc and watcher_proc.poll() is None:
            watcher_proc.terminate()
        server.shutdown()


if __name__ == "__main__":
    main()
