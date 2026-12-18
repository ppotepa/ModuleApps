import json, shutil, socket, subprocess, sys, tempfile, time
from pathlib import Path
from urllib.request import urlopen

tool = [sys.executable, str(Path(__file__).resolve().parents[1]/'tools'/'Release.py')]
def run(*args):
    subprocess.run([*tool,*args],check=True,timeout=10)

def await_result(name, success=True):
    end = time.monotonic()+25
    while time.monotonic()<end:
        assert runner.poll() is None
        if result.exists():
            data = json.loads(result.read_text())
            assert data['version']==name and bool(data.get('ready'))==success, data
            result.unlink()
            with urlopen(url+'/stock/A12',timeout=3) as response:
                assert json.load(response)['units']==14
            return json.loads((store/'active.json').read_text())['version']
        time.sleep(.15)
    raise AssertionError(name)

with tempfile.TemporaryDirectory() as tmp, socket.socket() as sock:
    store = Path(tmp)
    result = store/'result.json'
    sock.bind(('127.0.0.1',0))
    port = str(sock.getsockname()[1])
    sock.close()
    url = 'http://127.0.0.1:'+port
    for name in ['v1','v2','broken']:
        path = store/'releases'/name
        shutil.copytree(sys.argv[1],path)
        if name=='broken':
            (path/'application.json').write_text('{}')
        run('lock',path,'Stockroom.dll')
        if name=='v1':
            tamper = path/'unexpected.txt'
            tamper.write_text('tamper')
            assert subprocess.run([*tool,'verify',path],capture_output=True).returncode
            tamper.unlink()
    run('select',store,'v1')
    runner = subprocess.Popen([*tool,'serve',store,'--port',port,'--timeout','8',
        '--option=--Logging:LogLevel:Default=Warning'], stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    try:
        assert await_result('v1')=='v1'
        run('select',store,'v2')
        assert await_result('v2')=='v2'
        run('rollback',store)
        assert await_result('v1')=='v1'
        run('select',store,'broken')
        assert await_result('broken',False)=='v1'
        print('PASS checksum guard, update, manual rollback and failed startup recovery')
    finally:
        run('stop',store)
        assert runner.wait(timeout=15)==0
