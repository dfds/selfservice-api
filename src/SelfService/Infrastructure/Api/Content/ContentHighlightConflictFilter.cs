using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SelfService.Infrastructure.Api.Content;

public sealed class ContentHighlightConflictFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var postgres = context.Exception switch
        {
            PostgresException error => error,
            DbUpdateException { InnerException: PostgresException error } => error,
            _ => null,
        };
        if (
            postgres?.SqlState != PostgresErrorCodes.UniqueViolation
            || postgres.ConstraintName != "UX_ContentItem_Highlighted"
        )
            return;

        context.Result = new ConflictObjectResult(
            new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Highlighted content changed.",
                Detail = "Another request changed the highlighted content. Refresh and retry.",
            }
        );
        context.ExceptionHandled = true;
    }
}
