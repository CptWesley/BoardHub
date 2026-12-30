namespace BoardHub.Core;

/// <summary>What to show to a user who has to sign in: open the address in any browser and enter the code there.</summary>
public sealed class DeviceCodePrompt
{
    internal DeviceCodePrompt(string userCode, Uri verificationUri, DateTimeOffset expiresAt)
    {
        UserCode = userCode;
        VerificationUri = verificationUri;
        ExpiresAt = expiresAt;
    }

    /// <summary>The code the user has to enter.</summary>
    public string UserCode { get; }

    /// <summary>The page on which the user has to enter the code.</summary>
    public Uri VerificationUri { get; }

    /// <summary>When the code stops working.</summary>
    public DateTimeOffset ExpiresAt { get; }
}
