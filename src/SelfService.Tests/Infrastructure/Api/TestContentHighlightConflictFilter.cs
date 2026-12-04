using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Infrastructure.Api.Content;

namespace SelfService.Tests.Infrastructure.Api;

public class TestContentHighlightConflictFilter
{
    [Theory]
    [InlineData("23505", "UX_ContentItem_Highlighted", false, true)]
    [InlineData("23505", "UX_ContentItem_Highlighted", true, true)]
    [InlineData("23505", "OtherConstraint", true, false)]
    [InlineData("23514", "UX_ContentItem_Highlighted", false, false)]
    public void only_highlight_unique_violations_become_conflicts(
        string code,
        string constraint,
        bool wrapped,
        bool handled
    )
    {
        var error = new PostgresException(
            "Database detail must not be exposed",
            "ERROR",
            "ERROR",
            code,
            constraintName: constraint
        );
        var context = new ExceptionContext(
            new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>()
        )
        {
            Exception = wrapped ? new DbUpdateException("Save failed", error) : error,
        };
        new ContentHighlightConflictFilter().OnException(context);
        Assert.Equal(handled, context.ExceptionHandled);
        if (handled)
        {
            var response = Assert.IsType<ConflictObjectResult>(context.Result);
            var problem = Assert.IsType<ProblemDetails>(response.Value);
            Assert.Equal(409, problem.Status);
            Assert.Contains("retry", problem.Detail!);
            Assert.DoesNotContain("Database detail", problem.Detail!);
        }
        else
            Assert.Null(context.Result);
    }
}
