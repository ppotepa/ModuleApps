"""Bounded-memory localhost Stockroom load test, including host and worker samples."""
import tempfile, argparse, concurrent.futures, json, os, secrets, socket, subprocess, time
from collections import Counter
from pathlib import Path
from urllib.request import Request, urlopen

parser = argparse.ArgumentParser()
parser.add_argument('release',type=Path)
parser.add_argument('--replicas',type=int,choices=range(1,65),default=2)
parser.add_argument('--seconds',type=int,default=10)
parser.add_argument('--clients',type=int,default=8)
args = parser.parse_args()
assert args.seconds>0 and 1<=args.clients<=128
with socket.socket() as s:
    s.bind(('127.0.0.1',0))
    url='http://127.0.0.1:'+str(s.getsockname()[1])

def get(path):
    with urlopen(url+path,timeout=5) as r:
        return json.load(r)

def load():
    samples=Counter()
    errors=0
    while time.monotonic()<deadline:
        begin=time.monotonic()
        try:
            if get('/stock/A12')['units']!=14:
                errors+=1
                continue
            samples[int((time.monotonic()-begin)*1000)]+=1
        except (OSError,ValueError):
            errors+=1
    return samples,errors

cpu={}
def sample():
    state=get('/healthz/instances')
    assert state['processId']==proc.pid
    workers=[i for pool in state['pools'] for i in pool['instances'] if i['processId']]
    for p in [state,*workers]:
        cpu[p['processId']]=p['cpuMilliseconds']
    return sum(p['memoryBytes'] for p in [state,*workers]),state['ready'] and state['pools'][0]['ready']==args.replicas

config=Path(__file__).resolve().parents[1]/'samples/Stockroom/deployment.json'
settings=json.loads(config.read_text())
settings['modules']['stock.warehouse'].update(replicas=args.replicas,maxReplicas=args.replicas,targetConcurrency=0)
temp=tempfile.TemporaryDirectory()
config=Path(temp.name)/'deployment.json'
config.write_text(json.dumps(settings))
token=secrets.token_hex(24)
proc=subprocess.Popen(['dotnet',str(args.release.resolve()/'Stockroom.dll'),'--Deployment='+str(config),
    '--urls='+url,'--Logging:LogLevel:Default=Warning'], env=dict(os.environ,MODULEAPPS_ADMIN_TOKEN=token))
try:
    for _ in range(150):
        assert proc.poll() is None
        try:
            peak,ready=sample()
            if ready: break
        except OSError: pass
        time.sleep(.1)
    else: raise RuntimeError('startup timeout')
    baseline=sum(cpu.values())
    start=time.monotonic()
    deadline=start+args.seconds
    with concurrent.futures.ThreadPoolExecutor(args.clients) as executor:
        tasks=[executor.submit(load) for _ in range(args.clients)]
        while time.monotonic()<deadline:
            peak=max(peak,sample()[0])
            time.sleep(.25)
    elapsed=time.monotonic()-start
    sample()
    histogram=Counter()
    errors=0
    for task in tasks:
        counts,failed=task.result()
        histogram.update(counts)
        errors+=failed
    count=histogram.total()
    cumulative=0
    for bucket,n in sorted(histogram.items()):
        cumulative+=n
        if cumulative>=count*.95: break
    assert count>0
    print(f'{args.replicas} replicas, {args.clients} clients, {elapsed:.2f}s, {count} successes, {errors} errors, {count/elapsed:.1f} req/s, '
          f'p95 < {bucket+1} ms, peak sampled RSS {peak/1048576:.1f} MiB, CPU {(sum(cpu.values())-baseline)/1000:.2f}s')
    assert errors==0
finally:
    if proc.poll() is None:
        try:
            urlopen(Request(url+'/_admin/stop',method='POST',headers={'Authorization':'Bearer '+token}),timeout=3).close()
            proc.wait(timeout=20)
        finally:
            if proc.poll() is None:
                proc.kill()
                proc.wait()
    temp.cleanup()
