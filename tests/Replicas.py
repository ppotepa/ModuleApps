"""Local replica placement and recovery, including calls from a second worker."""
import json, os, secrets, socket, subprocess, sys, tempfile, time, urllib.request, urllib.error
from pathlib import Path

root = Path(__file__).resolve().parents[1]
release = Path(sys.argv[1]).resolve()
token = secrets.token_hex(24)
def api(path, post=False, auth=True):
    req = urllib.request.Request(url + path, method='POST' if post else 'GET')
    if auth and post:
        req.add_header('Authorization', 'Bearer ' + token)
    with urllib.request.urlopen(req,timeout=4) as response:
        return response.status if post else json.load(response)

def wait(check, timeout=20):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        assert process.poll() is None
        try:
            state = api('/healthz/instances')
            pool = next(p for p in state['pools'] if p['name']=='stock.warehouse')
            if check(pool, state): return pool
        except OSError: pass
        time.sleep(.1)
    raise AssertionError('condition timed out: '+str(locals().get('state')))

with tempfile.TemporaryDirectory() as tmp:
    config = Path(tmp)/'deployment.json'
    def configure(name, **settings):
        config.write_text(json.dumps({'modules':{name:settings}}))
    command = ['dotnet',str(release/'Stockroom.dll'),'--Deployment='+str(config),'--Logging:LogLevel:Default=Warning']
    configure('stock.counter',replicas=2)
    rejected = subprocess.run(command,capture_output=True,timeout=10)
    assert rejected.returncode and b'IStatelessModule' in rejected.stderr, rejected.stderr
    print('PASS singleton replication refused')
    for placement in [[], ['--Isolate=stock.counter']]:
        configure('stock.warehouse',replicas=2,maxReplicas=3,minimumReady=1,routing='round-robin')
        with socket.socket() as sock:
            sock.bind(('127.0.0.1',0))
            url='http://127.0.0.1:'+str(sock.getsockname()[1])
        process = subprocess.Popen(command+placement+['--urls='+url],env=dict(os.environ,MODULEAPPS_ADMIN_TOKEN=token),
                                   stdout=subprocess.PIPE)
        try:
            initial = wait(lambda pool,state: state['ready'] and pool['ready']==2)
            assert len({i['processId'] for i in initial['instances'] if i['ready']})==2
            time.sleep(.45)
            for _ in range(10): assert api('/stock/A12')['units']==14
            balanced = wait(lambda p,s: all(i['completed']==5 for i in p['instances'][:2]))
            try: api('/_admin/scale/stock.warehouse/3',True,False); raise AssertionError('anonymous scaling')
            except urllib.error.HTTPError as error: assert error.code==401
            assert api('/_admin/scale/stock.warehouse/3',True)==202
            wait(lambda p,s:p['ready']==3)
            assert api('/_admin/scale/stock.warehouse/2',True)==202
            wait(lambda p,s:p['ready']==2 and not p['instances'][2]['processId'])
            first = balanced['instances'][0]
            assert api('/_admin/restart/'+str(first['node']),True)==202
            wait(lambda p,s:s['ready'] and p['state']=='degraded')
            assert api('/stock/A12')['units']==14
            wait(lambda p,s:p['ready']==2 and p['instances'][0]['processId']!=first['processId'])
            print('PASS replica rotation, authenticated scale, drain, minimum readiness and restart', placement)
        finally:
            process.terminate()
            process.communicate(timeout=18)
