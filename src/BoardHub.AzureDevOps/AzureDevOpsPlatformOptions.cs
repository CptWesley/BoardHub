using BoardHub.Core;

namespace BoardHub.AzureDevOps;

#pragma warning disable QW0011 // Consumers of .NET Standard may use a C# version without init-only properties.

/// <summary>Options for an <see cref="AzureDevOpsPlatform"/>. They are read once, when the platform is created.</summary>
public sealed class AzureDevOpsPlatformOptions
{
    /// <summary>
    /// The address of an Azure DevOps Server without the collection, such as "https://devops.example.com" or
    /// "https://devops.example.com/tfs"; null for dev.azure.com.
    /// </summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>Authenticates the requests; null for anonymous access, which only reaches public projects.</summary>
    public IAzureDevOpsAuthentication? Authentication { get; set; }

    /// <summary>Keeps responses to avoid repeated requests; null to send every request.</summary>
    public IPlatformRequestCache? Cache { get; set; }

    /// <summary>The clock for everything that depends on time, such as renewing tokens; null for the system clock.</summary>
    public TimeProvider? TimeProvider { get; set; }
}
