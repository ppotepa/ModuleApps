"""Local single-supervisor releases. All files and control requests must be trusted."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import time
from urllib.request import build_opener, ProxyHandler, Request

http = build_opener(ProxyHandler({}))
LOCK = 'release.lock.json'


def save(path, data):
    tmp = path.with_suffix('.'+secrets.token_hex(8))
    tmp.write_text(json.dumps(data, indent=2, sort_keys=True)+'\n', encoding='utf8')
    os.replace(tmp, path)


def load(path):
    return json.loads(path.read_text(encoding='utf8')) if path.exists() else {}


def version(value):
    if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._-]{0,80}', value):
        raise ValueError('Invalid release identifier')
    return value


def inventory(folder):
    files = {}
    for item in [folder, *folder.rglob('*')]:
        if item.is_symlink() or getattr(item, 'is_junction', lambda: False)():
            raise ValueError('Linked release paths are forbidden')
        if item.is_file() and item != folder/LOCK:
            with item.open('rb') as stream:
                digest = hashlib.sha256()
                for chunk in iter(lambda: stream.read(1024*1024), b''):
                    digest.update(chunk)
                files[item.relative_to(folder).as_posix()] = digest.hexdigest()
    return files


def verify(folder):
    lock = load(folder/LOCK)
    if (lock.get('version') != version(folder.name) or lock.get('sha256') != inventory(folder)
            or lock.get('entry') not in lock['sha256'] or not lock['entry'].endswith('.dll')):
        raise ValueError('Invalid release or checksum mismatch in '+str(folder))
    return lock['entry']


def serve(store, args):
    url = 'http://127.0.0.1:'+str(args.port)
    token = os.environ.get('MODULEAPPS_ADMIN_TOKEN') or secrets.token_hex(32)
    if len(token)<24:
        raise ValueError('Admin token too short')
    current = store/'active.json'
    pending = store/'request.json'
    child = None

    def stop():
        nonlocal child
        if child is None or child.poll() is not None:
            return
        try:
            with http.open(url+'/healthz/instances',timeout=2) as res:
                if json.load(res)['processId'] == child.pid:
                    req = Request(url+'/_admin/stop', method='POST', headers={'Authorization':'Bearer '+token})
                    http.open(req, timeout=2).close()
                    child.wait(timeout=args.timeout)
        except (OSError, ValueError, KeyError, subprocess.TimeoutExpired):
            pass
        if child.poll() is None:
            child.kill()
            child.wait()

    def start(name):
        nonlocal child
        directory = store/'releases'/version(name)
        entry = verify(directory)
        child = subprocess.Popen(['dotnet',entry,*args.option,'--urls='+url,'--DataDir='+str(store/'data')],
            cwd=directory, env=dict(os.environ, MODULEAPPS_ADMIN_TOKEN=token))
        deadline = time.monotonic()+args.timeout
        while child.poll() is None and time.monotonic()<deadline:
            try:
                with http.open(url+'/healthz/instances',timeout=1) as res:
                    state = json.load(res)
                    if state['processId']==child.pid and state['ready']:
                        return
            except (OSError, ValueError, KeyError):
                pass
            time.sleep(.15)
        raise RuntimeError('Release failed readiness: '+name)

    active = load(current)
    try:
        if active:
            start(active['version'])
        while True:
            if child is not None and child.poll() is not None:
                raise RuntimeError('AppHost exited unexpectedly')
            if not pending.exists():
                time.sleep(.2)
                continue
            os.replace(pending, store/'processing.json')
            req = load(store/'processing.json')
            if req.get('stop'):
                return
            name = version(req['version'])
            switched = False
            try:
                verify(store/'releases'/name)
                if name != active.get('version'):
                    stop()
                    switched = True
                    start(name)
                    new = dict(version=name, previous=active.get('version'))
                    save(current, new)
                    active = new
            except (ValueError, RuntimeError, OSError) as exc:
                if switched:
                    stop()
                    child = None
                    if active:
                        start(active['version'])
                save(store/'result.json',dict(version=name,error=str(exc)))
            else:
                save(store/'result.json',dict(version=name,ready=True))
    finally:
        stop()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('action',choices=['lock','verify','select','rollback','stop','serve'])
    parser.add_argument('path',type=Path)
    parser.add_argument('value',nargs='?')
    parser.add_argument('--port',type=int,default=5080)
    parser.add_argument('--timeout',type=int,default=30)
    parser.add_argument('--option',action='append',default=[])
    args = parser.parse_args()
    root = args.path.absolute()
    if args.action=='lock':
        files = inventory(root)
        if args.value not in files or not args.value.endswith('.dll'):
            parser.error('Supply a published entry DLL')
        save(root/LOCK, dict(version=version(root.name), entry=args.value, sha256=files))
    elif args.action=='verify':
        print(verify(root))
    elif args.action=='serve':
        serve(root,args)
    elif args.action=='stop':
        save(root/'request.json',dict(stop=True))
    else:
        name = args.value if args.action=='select' else load(root/'active.json').get('previous')
        if not name:
            parser.error('No target version')
        verify(root/'releases'/version(name))
        save(root/'request.json',dict(version=name))


if __name__=='__main__':
    main()
