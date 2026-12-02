using SelfService.Infrastructure.OnePassword;

namespace SelfService.Tests.TestDoubles;

public class FakeOpMgmtClient : IOpMgmtClient
{
    // 1Password's last_auth_at for users built with User(), unless given.
    public const string LastAuth = "2026-11-29T12:00:00Z";
    public static readonly DateTime RecoveryBegan = new(2026, 11, 30, 11, 50, 0, DateTimeKind.Utc);

    // By-email answers by address; an address without one is a 404.
    public Dictionary<string, OpMgmtResult> ByEmail { get; } = new();

    // By-id answers, consumed in order; the last one repeats.
    public Queue<OpMgmtResult> ById { get; } = new();
    public Queue<OpMgmtResult> Begin { get; } = new();
    public Queue<OpMgmtResult> Complete { get; } = new();
    public Func<Task<OpMgmtResult>>? CompleteHandler { get; set; }
    public OpMgmtStatusDto? Status { get; set; } = new() { CompleterHealthy = true };

    // Makes the next CompleteRecovery throw, once.
    public bool ThrowOnNextComplete { get; set; }

    public List<(string Email, string Actor)> ByEmailCalls { get; } = new();
    public List<(string Id, string Actor)> ByIdCalls { get; } = new();
    public List<(string Id, string Email, string Actor)> BeginCalls { get; } = new();
    public List<(string Id, string Email, string Actor)> CompleteCalls { get; } = new();
    public int StatusCalls { get; private set; }

    // "by-email", "by-id", "begin" and "complete", in call order.
    public List<string> Log { get; } = new();

    public static OpMgmtUserDto User(
        string state = OnePasswordUserState.Active,
        string email = "jane.doe@dfds.com",
        bool isProtected = false,
        string type = "MEMBER",
        string id = "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
        DateTime? updatedAt = null,
        string? lastAuthAt = LastAuth
    ) =>
        new()
        {
            Id = id,
            Email = email,
            Name = "Jane Doe",
            State = state,
            Type = type,
            Protected = isProtected,
            UpdatedAt = (
                updatedAt
                ?? (
                    state switch
                    {
                        OnePasswordUserState.RecoveryStarted => RecoveryBegan,
                        OnePasswordUserState.RecoveryAccepted => RecoveryBegan.AddMinutes(9),
                        _ => (DateTime?)null,
                    }
                )
            )?.ToString("O"),
            LastAuthAt = lastAuthAt,
        };

    public static OpMgmtResult Ok(OpMgmtUserDto user, int status = 200) =>
        new(OpMgmtOutcome.Ok, status, user, State: user.State);

    public static OpMgmtResult Refused(int status, string reason, string? state) =>
        new(OpMgmtOutcome.Refused, status, Reason: reason, State: state);

    public static readonly OpMgmtResult NotFound = new(OpMgmtOutcome.NotFound, 404, Reason: OpMgmtRefusal.NotFound);

    public Task<OpMgmtResult> GetUserByEmail(
        string email,
        string actingUser,
        CancellationToken cancellationToken = default
    )
    {
        ByEmailCalls.Add((email, actingUser));
        Log.Add("by-email");
        return Task.FromResult(ByEmail.GetValueOrDefault(email, NotFound));
    }

    public Task<OpMgmtResult> GetUser(string id, string actingUser, CancellationToken cancellationToken = default)
    {
        ByIdCalls.Add((id, actingUser));
        Log.Add("by-id");
        return Task.FromResult(ById.Count > 1 ? ById.Dequeue() : ById.Peek());
    }

    public Task<OpMgmtResult> BeginRecovery(
        string id,
        string email,
        string actingUser,
        CancellationToken cancellationToken = default
    )
    {
        BeginCalls.Add((id, email, actingUser));
        Log.Add("begin");
        return Task.FromResult(Begin.Dequeue());
    }

    public Task<OpMgmtResult> CompleteRecovery(
        string id,
        string email,
        string actingUser,
        OpMgmtUserDto snapshot,
        CancellationToken cancellationToken = default
    )
    {
        CompleteCalls.Add((id, email, actingUser));
        Log.Add("complete");
        if (ThrowOnNextComplete)
        {
            ThrowOnNextComplete = false;
            throw new HttpRequestException("boom");
        }
        return CompleteHandler?.Invoke() ?? Task.FromResult(Complete.Dequeue());
    }

    public Task<OpMgmtStatusDto?> GetStatus(CancellationToken cancellationToken = default)
    {
        StatusCalls++;
        return Task.FromResult(Status);
    }
}
