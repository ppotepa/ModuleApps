import json, os, secrets, socket, subprocess, sys, tempfile, time
from pathlib import Path
from urllib.request import Request, urlopen
from urllib.error import HTTPError

dll = Path(sys.argv[1]).resolve()/'Stockroom.dll'
config = Path(__file__).resolve().parents[1]/'samples/Stockroom/features.json'
command = ['dotnet',str(dll),'--Logging:LogLevel:Default=Warning']
with tempfile.TemporaryDirectory() as tmp:
    path = Path(tmp)/'policy.json'
    for name in ['stock.warehouse/unknown','stock.warehouse/lookup']:
        path.write_text(json.dumps({'modules':{},'features':{name:'disabled'}}))
        failed = subprocess.run(command+['--Deployment='+str(path)],capture_output=True,timeout=10)
        assert failed.returncode and (b'Unknown features' if 'unknown' in name else b'Invalid provider') in failed.stderr,failed.stderr[:600]
    print('PASS flags reject unknown feature and disabled required provider')

def address():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1',0))
        return 'http://127.0.0.1:'+str(sock.getsockname()[1])

def wait(url,proc):
    for _ in range(150):
        assert proc.poll() is None
        try:
            with urlopen(url+'/healthz/instances',timeout=2) as res:
                state=json.load(res)
                if state['ready'] and all(p['ready']==p['desired'] for p in state['pools']): return state
        except OSError: pass
        time.sleep(.1)
    raise TimeoutError('Host did not become ready')

for opts in [[], ['--Isolate=stock.counter,stock.warehouse']]:
    url = address()
    proc = subprocess.Popen(command+opts+['--Deployment='+str(config),'--urls='+url],stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
    try:
        state = wait(url,proc)
        instances = next(p for p in state['pools'] if p['name']=='stock.warehouse.lookup')['instances']
        assert len({i['processId'] for i in instances})==2
        time.sleep(.4)
        for _ in range(6):
            with urlopen(url+'/stock/A12',timeout=4) as res: assert json.load(res)['units']==14
        time.sleep(.5)
        instances=next(p for p in wait(url,proc)['pools'] if p['name']=='stock.warehouse.lookup')['instances']
        assert [i['completed'] for i in instances]==[3,3]
        print('PASS dedicated feature pool',opts)
    finally:
        if proc.poll() is None: proc.terminate()
        out,_=proc.communicate(timeout=18)
        if out: print(out.decode(errors='replace')[-1000:])


with tempfile.TemporaryDirectory() as tmp:
    env=dict(os.environ,MODULEAPPS_REMOTE_TOKEN=secrets.token_hex(32))
    processes=[]
    def launch(mode,*extra):
        config=Path(tmp)/f'{len(processes)}.json'
        config.write_text(json.dumps({'modules':{},'features':{'stock.warehouse/lookup':mode}}))
        url=address()
        proc=subprocess.Popen(command+['--Deployment='+str(config),'--urls='+url,*extra],env=env)
        processes.append(proc)
        wait(url,proc)
        return url
    def expect(req,status):
        try:
            with urlopen(req,timeout=5) as res: raise AssertionError(res.status)
        except HTTPError as exc:
            assert exc.code==status,(exc.code,exc.read())
    try:
        flags=Path(tmp)/'flags.json'
        flags.write_text(json.dumps({'modules':{},'features':{'stock.counter/checkstock':'disabled'}}))
        no_api = address()
        proc = subprocess.Popen(command+['--Deployment='+str(flags),'--urls='+no_api])
        processes.append(proc)
        wait(no_api,proc)
        expect(no_api+'/stock/A12',404)
        print('PASS optional HTTP feature removed with its registrations')
        server=launch('expose')
        expect(Request(server+'/_modules/remote',data=b'{}'),401)
        headers={'Authorization':'Bearer '+env['MODULEAPPS_REMOTE_TOKEN'],'Content-Type':'application/json'}
        for target in ['stock.counter','stock.warehouse.lookup']:
            invalid={'targetModule':target, 'operation':'unknown@1', 'payload':'e30=', 'sourceModule':'stock.counter'}
            expect(Request(server+'/_modules/remote',headers=headers,data=json.dumps(invalid).encode()),400)
        clients=[launch(server),launch(server,'--Isolate=stock.counter')]
        for url in clients:
            with urlopen(url+'/stock/A12',timeout=5) as res: assert json.load(res)['units']==14
        processes[1].terminate()
        processes[1].wait(timeout=8)
        for url in clients: expect(url+'/stock/A12',503)
        print('PASS authenticated remote execution from host and worker, no local fallback on outage')
    finally:
        for proc in processes:
            if proc.poll() is None: proc.terminate()
            proc.wait(timeout=10)
