using Microsoft.EntityFrameworkCore;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests;

internal static class LegacyContentSchema
{
    public static async Task CreateTables(SelfServiceDbContext db)
    {
        foreach (
            var script in new[]
            {
                "20260407120000_create-events-tables.sql",
                "20260422100000_create-news-table.sql",
                "20260805100000_add-frontpage-summary-to-news-item.sql",
                "20250624195214_add-table-for-release-notes.sql",
                "20250716110416_drop-release-note-history-foreign-key.sql",
            }
        )
            await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(script));
    }
}
