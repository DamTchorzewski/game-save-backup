using System.Reflection;

using NetArchTest.Rules;

namespace SaveVault.Architecture.Tests;

/// <summary>The dependency rule of docs/architecture.md: inner layers never see outer ones.</summary>
public sealed class DependencyRuleTests
{
    private static readonly Assembly Domain = typeof(Domain.AssemblyMarker).Assembly;
    private static readonly Assembly Application = typeof(Application.AssemblyMarker).Assembly;
    private static readonly Assembly Storage = typeof(Storage.AssemblyMarker).Assembly;
    private static readonly Assembly Infrastructure = typeof(Infrastructure.AssemblyMarker).Assembly;

    [Fact]
    public void Domain_references_nothing_but_the_bcl()
    {
        var references = Domain.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.All(references, name => Assert.True(
            name.StartsWith("System", StringComparison.Ordinal) || name == "netstandard",
            $"SaveVault.Domain references {name}"));
    }

    [Fact]
    public void Domain_does_not_depend_on_other_layers() =>
        AssertNoDependency(Domain, "SaveVault.Application", "SaveVault.Storage", "SaveVault.Infrastructure",
            "SaveVault.Desktop", "SaveVault.Cli", "SaveVault.Watcher");

    [Fact]
    public void Application_depends_on_the_domain_only() =>
        AssertNoDependency(Application, "SaveVault.Storage", "SaveVault.Infrastructure", "SaveVault.Desktop",
            "SaveVault.Cli", "SaveVault.Watcher");

    [Fact]
    public void Storage_is_a_library_of_its_own() =>
        AssertNoDependency(Storage, "SaveVault.Domain", "SaveVault.Application", "SaveVault.Infrastructure",
            "SaveVault.Desktop", "SaveVault.Cli", "SaveVault.Watcher");

    [Fact]
    public void Infrastructure_does_not_depend_on_the_hosts() =>
        AssertNoDependency(Infrastructure, "SaveVault.Desktop", "SaveVault.Cli", "SaveVault.Watcher");

    private static void AssertNoDependency(Assembly assembly, params string[] forbidden)
    {
        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult();
        Assert.True(result.IsSuccessful,
            $"{assembly.GetName().Name} depends on a forbidden layer: "
            + string.Join(", ", result.FailingTypeNames ?? []));
    }
}
