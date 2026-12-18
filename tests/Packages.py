"""Rebuild Stockroom outside the repository against freshly packed local NuGets."""
import os
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

root = Path(__file__).resolve().parents[1]
feed = root / 'artifacts/packages'
version = ET.parse(root / 'platform/Directory.Build.props').findtext('.//VersionPrefix')
with tempfile.TemporaryDirectory(prefix='moduleapps-package-') as name:
    sample = Path(name) / 'Stockroom'
    shutil.copytree(root / 'samples/Stockroom', sample, ignore=shutil.ignore_patterns('bin','obj','.test-*'))
    shutil.copy2(root / 'Directory.Build.props', sample)
    env = dict(os.environ, NUGET_PACKAGES=str(Path(name) / 'cache'))
    # Packages from this checkout must never resolve to the public feed.
    config = ET.fromstring("""<configuration>
      <packageSources><clear/><add key="public" value="https://api.nuget.org/v3/index.json"/></packageSources>
      <packageSourceMapping>
        <packageSource key="local"><package pattern="ModuleApps.*"/></packageSource>
        <packageSource key="public"><package pattern="Microsoft.*"/><package pattern="System.*"/></packageSource>
      </packageSourceMapping>
    </configuration>""")
    ET.SubElement(config.find("packageSources"), "add", key="local", value=str(feed))
    ET.ElementTree(config).write(sample / "NuGet.Config", encoding="utf-8")
    for project in sample.rglob('*.csproj'):
        xml = ET.parse(project)
        for ref in xml.findall('.//ProjectReference'):
            if '/platform/' in ref.get('Include'):
                ref.tag = 'PackageReference'
                ref.set('Include', 'ModuleApps.' + Path(ref.get('Include')).stem)
                ref.set('Version', version)
        if project.stem in ('Warehouse', 'Counter'):
            ET.SubElement(xml.find('ItemGroup'), 'PackageReference', Include='ModuleApps.Analyzers', Version=version)
        xml.write(project, encoding='utf-8')

    def run(*cmd):
        subprocess.run(cmd, check=True, cwd=sample, env=env)

    run('dotnet','run','--project','tests','-c','Release')
    runtime = (sample/'tests/bin/Release/net10.0/Stockroom.Tests.runtimeconfig.json').read_text()
    assert 'Microsoft.AspNetCore.App' not in runtime, runtime
    release = Path(name)/'publish'
    run('dotnet','publish','Stockroom','-c','Release','-o',str(release),'-nr:false')
    run(sys.executable,str(root/'tests/Stockroom.py'),str(release))
    print('PASS local NuGet consumer, headless runtime and portable ModuleHost')
