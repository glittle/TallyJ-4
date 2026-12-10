using Microsoft.Extensions.Hosting;

namespace Backend.Configuration;

/// <summary>
/// Whether this process offers online voting. Derived from voter sign-in
/// methods. There is no second configuration key.
/// </summary>
public interface IOnlineVotingHost
{
    /// <summary>
    /// True when <see cref="SignInCapabilities"/> offers a voter login.
    /// </summary>
    bool Supported { get; }
}

/// <inheritdoc />
public sealed class OnlineVotingHost : IOnlineVotingHost
{
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;

    /// <summary>
    /// Reads the same sign-in evaluation the login pages use.
    /// </summary>
    public OnlineVotingHost(IConfiguration configuration, IHostEnvironment environment)
    {
        _configuration = configuration;
        _environment = environment;
    }

    /// <inheritdoc />
    public bool Supported =>
        SignInCapabilities.Evaluate(_configuration, _environment).OnlineVotingSupported;
}
