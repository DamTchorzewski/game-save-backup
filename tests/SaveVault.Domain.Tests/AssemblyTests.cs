namespace SaveVault.Domain.Tests;

public sealed class AssemblyTests
{
    [Fact]
    public void Assembly_loads() => Assert.Equal("SaveVault.Domain", typeof(AssemblyMarker).Assembly.GetName().Name);
}
