using SelfService.Domain.Models;

namespace SelfService.Domain.Services;

public interface IEventSignupService
{
    Task<IEnumerable<EventSignup>> GetActiveSignups();
}
