"""Exercise schema migration, recovery from lost acknowledgements and bounded IPC."""
import json
import pathlib
import socket
import sqlite3
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from contextlib import contextmanager, closing

root = pathlib.Path(__file__).resolve().parents[1]
exe = root / sys.argv[1] / 'AppHost.exe'


@contextmanager
def host(directory, *args):
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        url = 'http://127.0.0.1:' + str(sock.getsockname()[1])
    data = [] if any(arg.startswith('--DataDir=') for arg in args) else ['--DataDir=.']
    process = subprocess.Popen([exe, '--Demo=true', *data, '--Prefetch=false',
                                '--urls=' + url, *args], cwd=directory, stdout=subprocess.DEVNULL)
    try:
        for _ in range(100):
            assert process.poll() is None
            try:
                with urllib.request.urlopen(url + '/readyz', timeout=1):
                    break
            except OSError:
                time.sleep(.15)
        else:
            raise AssertionError('No readiness')
        yield url
    finally:
        process.terminate()
        process.wait()


def refresh(url):
    payload = b'{"from":"2026-01-03","to":"2026-01-03"}'
    req = urllib.request.Request(url + '/api/refresh', data=payload, headers={'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=8) as response:
        return json.load(response)


with tempfile.TemporaryDirectory(dir=root, prefix='.test-delivery-') as tmp:
    path = pathlib.Path(tmp) / 'demo.db'
    with closing(sqlite3.connect(path)) as db:
        db.executescript("""
            CREATE TABLE days(day INTEGER PRIMARY KEY, synced INTEGER NOT NULL,
                payload TEXT NOT NULL, revision INTEGER NOT NULL);
            PRAGMA user_version=1;
        """)
    with host(tmp) as url, closing(sqlite3.connect(path)) as db:
        assert db.execute('pragma user_version').fetchone()[0] == 3
        db.executescript("""
            CREATE TRIGGER reject_insert BEFORE INSERT ON catalog_outbox_delivery
            BEGIN SELECT RAISE(ABORT, 'no event'); END;
        """)
        try:
            refresh(url)
            raise AssertionError('import should roll back')
        except urllib.error.HTTPError as error:
            assert error.code == 503
        assert db.execute('select count(*) from days').fetchone()[0] == 0
        db.executescript("""
            DROP TRIGGER reject_insert;
            CREATE TRIGGER lose_ack BEFORE UPDATE OF delivered_utc ON catalog_outbox_delivery
            WHEN new.delivered_utc IS NOT NULL
            BEGIN SELECT RAISE(ABORT, 'lost acknowledgement'); END;
        """)
        assert refresh(url) == 1
        for _ in range(50):
            if db.execute("select attempts from catalog_outbox_delivery").fetchone() == (1,):
                break
            time.sleep(.1)
        else:
            raise AssertionError("worker did not record the lost acknowledgement")
        assert db.execute('select revision,recipient from catalog_outbox_delivery').fetchall() == [(1,'neo.dashboard')]
        print('PASS v1 migration and per-recipient atomic outbox commit')
    with closing(sqlite3.connect(path)) as db:
        db.executescript('drop trigger lose_ack;')
    with host(tmp) as url, closing(sqlite3.connect(path)) as db:
        for _ in range(50):
            if not db.execute('select revision from catalog_outbox_delivery where delivered_utc is null and dead_lettered_utc is null').fetchall():
                break
            time.sleep(.15)
        else:
            raise AssertionError('outbox did not drain after restart')
        with urllib.request.urlopen(url + '/api/events', timeout=5) as response:
            assert response.readline().strip() == b'data: 1'
        print('PASS retry acknowledgement after restart and Dashboard notification')

with tempfile.TemporaryDirectory(dir=root, prefix='.test-outbox-v2-') as tmp:
    path = pathlib.Path(tmp) / 'demo.db'
    with closing(sqlite3.connect(path)) as db:
        db.executescript("""
            CREATE TABLE days(day INTEGER PRIMARY KEY, synced INTEGER NOT NULL,
                payload TEXT NOT NULL, revision INTEGER NOT NULL);
            CREATE TABLE catalog_outbox(revision INTEGER PRIMARY KEY,
                first_day INTEGER NOT NULL,last_day INTEGER NOT NULL);
            INSERT INTO catalog_outbox VALUES(5,20639,20639);
            PRAGMA user_version=2;
        """)
    with host(tmp) as url, closing(sqlite3.connect(path)) as db:
        for _ in range(60):
            if not db.execute('select revision from catalog_outbox').fetchall():
                break
            time.sleep(.15)
        else:
            raise AssertionError('v2 outbox event was not expanded and delivered')
        with urllib.request.urlopen(url + '/api/events', timeout=5) as response:
            assert response.readline().strip() == b'data: 5'
        print('PASS v2 pending event migration and recipient fan-out')

# Use a stable working directory so worker teardown cannot lock a temporary directory.
with tempfile.TemporaryDirectory(dir=root, prefix='.test-depth-') as tmp:
    with host(root, '--Isolate=neo.catalog,neo.nasa-gateway', '--MaxCallDepth=1', '--DataDir=' + tmp) as url:
        try:
            refresh(url)
            raise AssertionError('nested IPC should exceed the configured depth')
        except urllib.error.HTTPError as error:
            assert json.load(error)['code'] == 'max_depth'
        print('PASS nested IPC preserves the depth budget')

# Dashboard holds the host's only dispatch slot while Catalog calls back into Gateway.
with tempfile.TemporaryDirectory(dir=root, prefix='.test-reentrant-') as tmp:
    with host(root, '--Isolate=neo.catalog', '--Messaging:MaxConcurrency=1',
              '--Messaging:QueueCapacity=0', '--DataDir=' + tmp) as url:
        refresh(url)
        with urllib.request.urlopen(url + '/api/events', timeout=5) as response:
            assert any(response.readline().strip() == b'data: 1' for _ in range(8))
        print('PASS nested IPC reuses the active host slot and asynchronous delivery follows')
