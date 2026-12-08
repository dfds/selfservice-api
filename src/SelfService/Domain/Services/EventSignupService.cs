using SelfService.Domain.Models;

namespace SelfService.Domain.Services;

public class EventSignupService : IEventSignupService
{
    private readonly IMemberRepository _members;

    public EventSignupService(IMemberRepository members) => _members = members;

    public async Task<IEnumerable<EventSignup>> GetActiveSignups() =>
        (await _members.GetAll())
            .Where(m => m.UserSettings.SignedUpForEvents)
            .Select(m => new EventSignup(m.Email, m.DisplayName ?? ""))
            .ToArray();
}
