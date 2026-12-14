namespace SaveVault.Application.Tests;

public sealed class AssemblyTests
{
    [Fact]
    public void Assembly_loads() => Assert.Equal("SaveVault.Application", typeof(AssemblyMarker).Assembly.GetName().Name);
}
