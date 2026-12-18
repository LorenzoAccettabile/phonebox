namespace PhoneBox.Agent;

/// <summary>
/// Which screen covers are wanted: each Cover or Uncover starts a round and ends the one before, and covers made for a
/// round that has ended are never shown, however late their thread gets to them.
/// </summary>
internal sealed class CoverRounds<T> where T : class
{
    private readonly Lock _gate = new();
    private T? _host;
    private int _round;

    /// <summary>Ends the current round and starts the next; <paramref name="old"/> is the host to close, if it was shown.</summary>
    public int Begin(out T? old)
    {
        lock (_gate)
        {
            (old, _host) = (_host, null);
            return ++_round;
        }
    }

    /// <summary>Shows the covers of <paramref name="round"/> unless it has ended; false when it has.</summary>
    public bool Claim(int round, T host, Action show)
    {
        lock (_gate)
        {
            if (round != _round) return false;
            show();
            _host = host;
            return true;
        }
    }
}
