"""Test analyzer on a disposable project with a missing Requires declaration."""
from pathlib import Path
import tempfile,subprocess
root=Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory(dir=root/'modules',prefix='.test-boundary-') as name:
    path=Path(name)
    (path/'Bad.csproj').write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="../../platform/SDK/SDK.csproj"/>
    <ProjectReference Include="../../platform/Contracts/Contracts.csproj"/>
  </ItemGroup>
</Project>""")
    (path/'Broken.cs').write_text("""using Modules;
using Neo;
[AppModule("test","1.0.0")]
internal sealed class Broken : AppModule {}
internal sealed class ClientConsumer(IClient<GetApproaches,ApproachesResult> client)
{
    internal object Use() => client;
}
""")
    result=subprocess.run(['dotnet','build','-c','Release','-p:UseSharedCompilation=false','-nr:false'],cwd=path,capture_output=True,text=True)
    assert result.returncode and 'MOD003' in result.stdout, result.stdout
    print('PASS MOD003 missing Requires')
