"""Exercise the actual IPC transport and supervisor. No external collector required."""
import secrets, concurrent.futures, contextlib, http.server, json, os, socket, subprocess, sys, tempfile, threading, time
from pathlib import Path
from urllib import request, error

lab = Path(sys.argv[1]).resolve()
token = secrets.token_hex(24)
received = []
class Collector(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        received.append((self.path, self.rfile.read(int(self.headers['Content-Length']))))
        self.send_response(200)
        self.end_headers()
    def log_message(self, *args): pass

def get(path, status=200, method='GET'):
    try:
        with request.urlopen(request.Request(url+path, method=method, headers={'Authorization':'Bearer '+token} if path.startswith('/_admin/') else {}), timeout=12) as res:
            data = res.read()
            assert res.status == status, res.status
            return json.loads(data) if data else None
    except error.HTTPError as ex:
        data = ex.read()
        assert ex.code == status, (path, ex.code, data)
        return json.loads(data)['code']

def wait(check, timeout=15):
    until = time.monotonic()+timeout
    pool = None
    while time.monotonic()<until:
        assert process.poll() is None
        try:
            state = get('/healthz/instances')
            pool = state['pools'][0]
            if state['ready'] and check(pool): return pool
        except (OSError, IndexError): pass
        time.sleep(.08)
    raise AssertionError(str(pool))

@contextlib.contextmanager
def run(**policy):
    global process, url
    with tempfile.TemporaryDirectory() as tmp, socket.socket() as sock:
        sock.bind(('127.0.0.1',0))
        url = 'http://127.0.0.1:'+str(sock.getsockname()[1])
        sock.close()
        config = Path(tmp)/'deployment.json'
        config.write_text(json.dumps({'modules':{'compute':policy}}))
        process = subprocess.Popen(['dotnet',str(lab/'ReplicaLab.dll'),'--Deployment='+str(config),'--urls='+url,
            '--Trace=true','--Logging:LogLevel:Default=Warning'],stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
            env=dict(os.environ, MODULEAPPS_ADMIN_TOKEN=token, OTEL_EXPORTER_OTLP_ENDPOINT='http://127.0.0.1:'+str(server.server_port),
                     OTEL_EXPORTER_OTLP_PROTOCOL='http/protobuf', OTEL_METRIC_EXPORT_INTERVAL='500', OTEL_BSP_SCHEDULE_DELAY='250'))
        try:
            wait(lambda p:p['ready']==policy.get('replicas',1))
            time.sleep(.3)
            yield
        finally:
            if process.poll() is None: process.terminate()
            output,_=process.communicate(timeout=18)
            if output: print(output.decode(errors="replace")[-1200:])

with http.server.ThreadingHTTPServer(('127.0.0.1',0), Collector) as server:
    threading.Thread(target=server.serve_forever,daemon=True).start()
    with run(replicas=2,routing='partition',failureThreshold=6):
        assert len({get('/run/0/tenant') for _ in range(8)})==1
        assert get('/run/-1/tenant',503)=='unavailable'
        wait(lambda p:sum(i['completed'] for i in p['instances'])==10)
        get('/all',method='POST')
        get('/one',method='POST')
        pool=wait(lambda p:sum(i['completed'] for i in p['instances'])==13)
        for i in pool['instances']:
            assert i['incoming']['compute']['probe/fixture.fanout@1']==1
        print('PASS partition affinity, bounded query failover, broadcast and competing subscribers')
        with concurrent.futures.ThreadPoolExecutor(1) as executor:
            slow=executor.submit(get,'/run/2200/tenant')
            pool=wait(lambda p:any(i['active'] for i in p['instances']))
            old=next(i for i in pool['instances'] if i['active'])
            get('/_admin/restart/'+str(old['node']),202,'POST')
            wait(lambda p:any(i['draining'] for i in p['instances']))
            assert get('/run/0/tenant')!=old['processId']
            assert slow.result()==old['processId']
            print('PASS drain finishes active work and redirects new requests')
    with run(failureThreshold=2,breakSeconds=1):
        for _ in range(2): assert get('/run/-2/a',500)=='internal_error'
        assert get('/run/0/a',503)=='circuit_open'
        time.sleep(1.2)
        assert get('/run/0/a')>0
        print('PASS open, half-open and recovered circuit')
    with concurrent.futures.ThreadPoolExecutor(4) as executor:
        with run(maxReplicas=2,targetConcurrency=1,scaleUpSeconds=1,scaleDownSeconds=1,
                 queueCapacity=0,operations={'fixture.work@1':1},routing='least-loaded'):
            task=executor.submit(get,'/run/3400/a')
            wait(lambda p:p['instances'][0]['active']==1)
            assert get('/run/0/b',429)=='busy'
            wait(lambda p:p['ready']==2)
            assert get('/run/0/c')!=task.result()
            wait(lambda p:p['desired']==1 and p['instances'][1]['processId'] is None)
            print('PASS operation bulkhead, scale out, least-loaded placement and idle drain')
        with run(stuckSeconds=1,drainSeconds=1):
            old=wait(lambda p:True)['instances'][0]['processId']
            task=executor.submit(get,'/run/-3/a',503)
            wait(lambda p:p['ready']==1 and p['instances'][0]['processId']!=old)
            assert task.result()=='unavailable'
            print('PASS hung worker recycled')
    server.shutdown()
    assert any(b'module.duration' in data for _,data in received), [p for p,_ in received]
    assert any(b'fixture.work' in data and p.endswith('traces') for p,data in received), set(p for p,_ in received)
    print('PASS OTLP metrics and traces exported to local collector')
