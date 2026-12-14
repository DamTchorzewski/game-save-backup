namespace SaveVault.Storage;

/// <summary>
/// Named points in the write paths where tests make the process "crash" (throw), to prove that a vault interrupted at
/// any of them opens again without losing a completed snapshot. A no-op in production.
/// </summary>
public sealed class FaultInjector
{
    public static FaultInjector None { get; } = new();

    /// <summary>Called with the name of each point the code passes; throw from it to simulate a crash there.</summary>
    public Action<string>? OnPoint { get; init; }

    internal void Hit(string point) => OnPoint?.Invoke(point);
}

/// <summary>Thrown by tests from <see cref="FaultInjector.OnPoint"/>.</summary>
public sealed class SimulatedCrashException : Exception
{
    public SimulatedCrashException()
    {
    }

    public SimulatedCrashException(string point)
        : base($"Simulated crash at {point}.")
    {
    }

    public SimulatedCrashException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
