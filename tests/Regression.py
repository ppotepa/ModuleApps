"""Black-box checks for public compatibility and storage readiness. No network access required."""
import json, pathlib, sqlite3, socket, subprocess, sys, tempfile, time, urllib.request, urllib.error
root = pathlib.Path(__file__).resolve().parents[1]
exe = root / (sys.argv[1] if len(sys.argv)>1 else 'out-v4') / 'AppHost.exe'
with tempfile.TemporaryDirectory(dir=root,prefix='.test-schema-') as tmp:
    path=pathlib.Path(tmp)
    subprocess.run([exe,'--Export',str(path)],check=True)
    file=path/'contracts/neo.nasa.track/v1.json'
    fields=json.loads(file.read_text())['outputSchema']['required']
    errors=[]
    lock=json.loads((root/'platform/Contracts/released.json').read_text())
    lock['neo.nasa.track@1']['outputSchema']['required'].append('newRequiredField')
    (path/'bad.json').write_text(json.dumps(lock))
    rejected=subprocess.run([exe,'--Export',str(path),'--VerifyContracts',str(path/'bad.json')],capture_output=True,timeout=20)
    assert rejected.returncode and b'CONTRACT002' in rejected.stderr, rejected.stderr
    print('PASS CONTRACT002 rejects a changed response')
    if set(fields) != {'asteroid','moon'}: errors.append('track@1 incompatible: '+str(fields))
    db=sqlite3.connect(path/'demo.db')
    db.execute('create table days(day integer primary key,synced integer not null,payload text not null,revision integer not null,extra text not null)')
    db.close()
    with socket.socket() as sock:
        sock.bind(('127.0.0.1',0))
        url='http://127.0.0.1:'+str(sock.getsockname()[1])
    p=subprocess.Popen([exe,'--Demo=true','--Prefetch=false','--DataDir=.', '--urls='+url],cwd=path,stdout=subprocess.DEVNULL)
    try:
        for i in range(60):
            try:
                state=json.load(urllib.request.urlopen(url+'/healthz/modules',timeout=1))
                if any(m['checks'] for m in state['modules']): break
            except OSError: pass
            time.sleep(.15)
        else: raise AssertionError('No diagnostics')
        if state['ready']: errors.append('incompatible SQLite schema passed readiness')
        if not any(not check['passed'] for m in state['modules'] for check in m['checks']): errors.append('missing failed check')
    finally:
        p.terminate()
        p.wait()
    assert not errors,errors
    print('PASS frozen track@1 and rejected invalid database')
