using System.Text.Json;
using Timetable.Web.Data;
using Timetable.Web.Models;

namespace Timetable.Web.Services;

public sealed class AuditService(TimetableDbContext db)
{
    public async Task RecordAsync(
        int schoolId,
        string? actor,
        string action,
        string entityType,
        string? entityId,
        object? details = null,
        CancellationToken cancellationToken = default)
    {
        db.AuditLog.Add(new AuditLogEntry
        {
            SchoolId = schoolId,
            Actor = actor,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details)
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
