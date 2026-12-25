#if NET && !NET8_0_OR_GREATER
namespace BoardHub.Tests;

/// <summary>Stands in for the class of xunit v3, which does not support these frameworks.</summary>
internal sealed class TestContext
{
    public static TestContext Current { get; } = new();

    public CancellationToken CancellationToken { get; } = CancellationToken.None;
}
#endif
