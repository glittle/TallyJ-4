using System.Net;

namespace Backend.Services;

/// <summary>
/// When this process started, and whether SQL migrate/seed has finished.
/// The host listens before that work. Until <see cref="MarkReady"/>, routes that
/// need the database answer 503. Sign-in capabilities, /api/version, and the health probe do not.
/// </summary>
public sealed class StartupReadiness
{
    /// <summary>
    /// Longest a health probe may wait for migrate/seed. IIS warmup uses this cap.
    /// Azure's health check must not pass waitSeconds; it should see 503 immediately.
    /// </summary>
    public const int MaxWaitSeconds = 180;

    private readonly TaskCompletionSource _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public bool IsReady => _ready.Task.IsCompletedSuccessfully;

    public void MarkReady() => _ready.TrySetResult();

    public static TimeSpan ClampWait(int waitSeconds) =>
        TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0, MaxWaitSeconds));

    /// <summary>
    /// <c>waitSeconds</c> holds a connection open. Only a loopback caller (IIS warmup)
    /// may do that. A public health check must see 503 immediately.
    /// </summary>
    public static bool AllowWait(IPAddress? remote)
    {
        if (remote is null)
        {
            return false;
        }

        if (IPAddress.IsLoopback(remote))
        {
            return true;
        }

        return remote.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(remote.MapToIPv4());
    }

    /// <summary>
    /// True when startup has finished, or when it finishes before <paramref name="timeout"/>.
    /// A zero timeout returns the current state without waiting.
    /// </summary>
    public async Task<bool> WaitUntilReadyAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (IsReady)
        {
            return true;
        }

        if (timeout <= TimeSpan.Zero)
        {
            return false;
        }

        var delay = Task.Delay(timeout, cancellationToken);
        var completed = await Task.WhenAny(_ready.Task, delay).ConfigureAwait(false);
        return completed == _ready.Task;
    }
}
