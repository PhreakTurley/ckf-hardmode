"""Serve or refresh the standalone faction roster reference."""
import argparse
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import os
import sys
import tempfile
from urllib.parse import urlsplit
import webbrowser

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'gui'))
from enemy_rosters import build_data, render_html

TARGET = ROOT / 'artifacts' / 'CKF Faction Spawn Rosters.html'


def roster_handler(source):
    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            if urlsplit(self.path).path != '/':
                self.send_error(404)
                return
            try:
                content = render_html(build_data(source))
            except (OSError, ValueError, RuntimeError, sqlite3.Error) as error:
                self.log_error('%s', error)
                self.send_error(503, 'Roster source could not be read', str(error))
                return
            self.send_response(200)
            self.send_header('Content-Type', 'text/html; charset=utf-8')
            self.send_header('Cache-Control', 'no-store')
            self.send_header('Content-Length', str(len(content)))
            self.end_headers()
            self.wfile.write(content)

    return Handler


def serve(source):
    with ThreadingHTTPServer(('127.0.0.1', 0), roster_handler(source)) as server:
        url = f'http://127.0.0.1:{server.server_port}/'
        print(f'Faction Spawn Rosters: {url} (keep this window open)', flush=True)
        webbrowser.open(url)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--write', action='store_true', help='refresh the standalone HTML snapshot')
    mode.add_argument('--serve', action='store_true', help='open a live view that rereads the database on each request')
    parser.add_argument('--data', type=Path, help='official SQLite database (default Official/data.db)')
    args = parser.parse_args()
    if args.serve:
        serve(args.data)
        return

    # Stage the live target immediately before building. A simultaneous edit
    # refuses the replacement rather than overwriting the other writer.
    def snapshot():
        return (TARGET.stat().st_mtime_ns, TARGET.read_bytes()) if TARGET.exists() else None

    before = snapshot()
    data = build_data(args.data)
    result = render_html(data)
    if args.write:
        if snapshot() != before:
            raise RuntimeError('Artifact changed during build; re-stage and retry')
        TARGET.parent.mkdir(parents=True, exist_ok=True)
        fd, staged = tempfile.mkstemp(prefix='faction-rosters-new-', suffix='.html', dir=TARGET.parent)
        try:
            with os.fdopen(fd, 'wb') as stream:
                stream.write(result)
                stream.flush()
                os.fsync(stream.fileno())
            if hashlib.sha256(Path(staged).read_bytes()).digest() != hashlib.sha256(result).digest():
                raise RuntimeError('Staged artifact hash mismatch')
            if snapshot() != before:
                raise RuntimeError('Artifact changed before commit; re-stage and retry')
            os.replace(staged, TARGET)
        finally:
            if Path(staged).exists():
                Path(staged).unlink()
        if hashlib.sha256(TARGET.read_bytes()).digest() != hashlib.sha256(result).digest():
            raise RuntimeError('Device read-back hash mismatch')
        print(f'Updated {TARGET}; SHA256 {hashlib.sha256(result).hexdigest()}')
    else:
        if before is None or before[1] != result:
            raise SystemExit('Artifact is stale; run with --write')
        print('Artifact matches the official source and template')
    print(json.dumps(data['provenance'], indent=2))
    if data['comparisonNotice']:
        print(data['comparisonNotice'])


if __name__ == '__main__':
    main()
