namespace SaveVault.Infrastructure.Tests;

public sealed class AssemblyTests
{
    [Fact]
    public void Assembly_loads() => Assert.Equal("SaveVault.Infrastructure", typeof(AssemblyMarker).Assembly.GetName().Name);
}
