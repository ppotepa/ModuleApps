"""Second-product acceptance test and local, end-to-end loopback benchmark."""
from pathlib import Path
import argparse
import http.client
import json
import os
import platform
import shutil
import socket
import statistics
import subprocess
import tempfile
import time

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('publish', type=Path)
parser.add_argument('--samples', type=int, default=20)
parser.add_argument('--report', type=Path)
args = parser.parse_args()
release = args.publish.resolve()
assert args.samples > 0
assert not any((release / (name + '.dll')).exists() for name in ['Dashboard', 'NasaGateway', 'Catalog', 'AppHost'])

def request(client, path):
    client.request('GET', path)
    response = client.getresponse()
    content = response.read()
    assert response.status == 200, (response.status, content)
    return json.loads(content)

def exercise(mode, worker_dir):
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    command = ['dotnet', str(release / 'Stockroom.dll'), '--urls=http://127.0.0.1:' + str(port),
               '--Messaging:MaxBytes=1024', '--Logging:LogLevel:Default=Warning', '--WorkerDirectory=' + str(worker_dir)]
    if mode:
        command.append('--Isolate=' + mode)
    with tempfile.TemporaryFile() as logs:
        started = time.monotonic()
        process = subprocess.Popen(command, cwd=release, stdout=logs, stderr=logs)
        try:
            while time.monotonic() - started < 25:
                if process.poll() is not None:
                    break
                client = http.client.HTTPConnection('127.0.0.1', port, timeout=3)
                try:
                    state = request(client, '/healthz/modules')
                    if state['ready']:
                        break
                except (OSError, AssertionError):
                    pass
                client.close()
                time.sleep(.1)
            else:
                raise RuntimeError('readiness timed out')
            assert process.poll() is None
            startup = time.monotonic() - started
            assert len({m['processId'] for m in state['modules']}) == (2 if mode else 1)
            assert request(client, '/stock/unknown')['units'] == 0
            # The first payload fits on request only. The second exceeds both limits.
            for length in (1010, 1050):
                client.request('GET', '/stock/' + 'X' * length)
                response = client.getresponse()
                error = json.loads(response.read())
                assert (response.status, error['code']) == (413, 'message_too_large'), (mode, error)
            expected = {'sku': 'A12', 'units': 14}
            for _ in range(10):
                assert request(client, '/stock/A12') == expected
            elapsed = []
            for _ in range(args.samples):
                before = time.perf_counter_ns()
                assert request(client, '/stock/A12') == expected
                elapsed.append((time.perf_counter_ns() - before) / 1e6)
            client.close()
            return dict(mode=mode or 'in-process', samples=args.samples,
                        startup_ms=round(startup * 1000), median_ms=round(statistics.median(elapsed), 3),
                        p95_ms=round(sorted(elapsed)[(len(elapsed)*95-1)//100], 3))
        except Exception:
            logs.seek(0)
            print(logs.read().decode(errors='replace')[-3500:])
            raise
        finally:
            if process.poll() is None:
                process.terminate()
            process.wait(timeout=10)

results = [exercise('', release)]
with tempfile.TemporaryDirectory(dir=root, prefix='.test-stock-') as name:
    isolated = Path(name)
    for filename in ['ModuleHost.exe' if os.name == 'nt' else 'ModuleHost',
                     'ModuleHost.dll', 'ModuleHost.deps.json', 'ModuleHost.runtimeconfig.json',
                     'Hosting.dll', 'Core.dll', 'Abstractions.dll', 'SDK.dll',
                     'Warehouse.dll', 'Stock.Contracts.dll']:
        shutil.copy2(release / filename, isolated / filename)
    assert not (isolated / 'Counter.dll').exists()
    results.append(exercise('stock.warehouse', isolated))
    # Windows releases the worker files when the parent monitor terminates.
    for _ in range(100):
        try:
            (isolated / 'Warehouse.dll').unlink()
            break
        except PermissionError:
            time.sleep(.1)
print('PASS independent worker without the product host or Counter implementation')
results.append(exercise('*', release))
report = dict(os=platform.system(), machine=platform.machine(),
              dotnet=subprocess.check_output(['dotnet','--version'],text=True).strip(), results=results)
print(json.dumps(report, indent=2))
if args.report:
    args.report.write_text(json.dumps(report, indent=2) + chr(10), encoding='utf-8')
