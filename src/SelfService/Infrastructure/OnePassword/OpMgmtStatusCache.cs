namespace SelfService.Infrastructure.OnePassword;

/// <summary>
/// op-mgmt's completer health, refreshed at most once per <see cref="Ttl"/>. A failed refresh keeps the
/// last answer.
/// </summary>
public class OpMgmtStatusCache
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly Func<DateTime> _now;
    private bool? _healthy;
    private DateTime _fetchedAt = DateTime.MinValue;

    public OpMgmtStatusCache()
        : this(() => DateTime.UtcNow) { }

    public OpMgmtStatusCache(Func<DateTime> now)
    {
        _now = now;
    }

    // Null until op-mgmt has answered once.
    public async Task<bool?> CompleterHealthy(IOpMgmtClient client, CancellationToken cancellationToken)
    {
        if (_now() - _fetchedAt < Ttl)
        {
            return _healthy;
        }

        await _refresh.WaitAsync(cancellationToken);
        try
        {
            if (_now() - _fetchedAt < Ttl)
            {
                return _healthy;
            }

            var status = await client.GetStatus(cancellationToken);
            if (status is not null)
            {
                _healthy = status.CompleterHealthy;
            }
            _fetchedAt = _now();
            return _healthy;
        }
        finally
        {
            _refresh.Release();
        }
    }
}
