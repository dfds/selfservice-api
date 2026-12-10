using Microsoft.Identity.Web;

namespace SelfService.Infrastructure.OnePassword;

public interface IOpMgmtTokenProvider
{
    Task<string?> GetAccessToken(CancellationToken cancellationToken = default);
}

public class OpMgmtTokenProvider : AppTokenProvider, IOpMgmtTokenProvider
{
    public OpMgmtTokenProvider(
        OpMgmtConfig config,
        ITokenAcquisition tokenAcquisition,
        ILogger<OpMgmtTokenProvider> logger
    )
        : base(config.Scope, "op-mgmt", tokenAcquisition, logger) { }
}
