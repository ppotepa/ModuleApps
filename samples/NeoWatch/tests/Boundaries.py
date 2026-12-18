"""Test analyzer on a disposable project with a missing Require declaration."""
from pathlib import Path
import tempfile,subprocess
root=Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory(dir=root/'modules',prefix='.test-boundary-') as name:
    path=Path(name)
    (path/'Bad.csproj').write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="../../../../platform/SDK/SDK.csproj"/>
    <ProjectReference Include="../../contracts/Catalog/Catalog.Contracts.csproj"/>
  </ItemGroup>
</Project>""")
    (path/'Broken.cs').write_text("""using Modules;
using Neo;
internal sealed class Broken : IAppModule
{
    public void Register(IModuleBuilder builder) => builder.WithIdentity("test","1.0.0");
    public void Unused(IModuleBuilder builder) => builder.Messages.Require<GetApproaches>();
}
internal sealed class ClientConsumer(IClient<GetApproaches,ApproachesResult> client, IRecipientPublisher<ApproachesChanged> events)
{
    internal object Use() => (client, events);
}
""")
    result=subprocess.run(['dotnet','build','-c','Release','-p:UseSharedCompilation=false','-nr:false'],cwd=path,capture_output=True,text=True)
    assert result.returncode and 'MOD003' in result.stdout, result.stdout
    assert 'Missing Require for GetApproaches' in result.stdout, result.stdout
    assert 'Missing Publish for ApproachesChanged' in result.stdout, result.stdout
    print('PASS MOD003 missing Require and Publish')
    (path/'Broken.cs').write_text((root/'templates/AppModule/Module.cs.template').read_text())
    subprocess.run(['dotnet','build','-c','Release','--no-restore','-p:UseSharedCompilation=false','-nr:false'],cwd=path,check=True)
    print('PASS Watchlist module template')
    project=path/'Bad.csproj'
    project.write_text(project.read_text().replace('</ItemGroup>', '<ProjectReference Include="../../../../platform/Hosting/Hosting.csproj"/></ItemGroup>'))
    result=subprocess.run(['dotnet','build','-c','Release','-p:UseSharedCompilation=false','-nr:false'],cwd=path,capture_output=True,text=True)
    assert result.returncode and 'MOD002' in result.stdout, result.stdout
    print('PASS MOD002 rejects Hosting reference')
