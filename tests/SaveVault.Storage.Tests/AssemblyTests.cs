namespace SaveVault.Storage.Tests;

public sealed class AssemblyTests
{
    [Fact]
    public void Assembly_loads() => Assert.Equal("SaveVault.Storage", typeof(AssemblyMarker).Assembly.GetName().Name);
}
