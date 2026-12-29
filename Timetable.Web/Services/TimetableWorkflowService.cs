using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;

namespace Timetable.Web.Services;

public sealed class TimetableWorkflowService(
    TimetableDbContext db,
    ConflictDetectionService conflicts,
    AuditService audit)
{
    public async Task<TimetableVersion> CreateDraftAsync(
        int schoolId,
        string name,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var current = await db.TimetableVersions
            .Where(x => x.SchoolId == schoolId && x.State == VersionState.Published)
            .OrderByDescending(x => x.PublishedAtUtc)
            .Include(x => x.Sessions)
                .ThenInclude(x => x.TeamAssignments)
            .Include(x => x.Sessions)
                .ThenInclude(x => x.Participants)
            .FirstOrDefaultAsync(cancellationToken);

        var draft = new TimetableVersion
        {
            SchoolId = schoolId,
            Name = name.Trim(),
            State = VersionState.Draft,
            CreatedBy = actor
        };

        if (current is not null)
        {
            foreach (var source in current.Sessions)
            {
                var copy = new TimetableSession
                {
                    Day = source.Day,
                    Start = source.Start,
                    End = source.End,
                    SubjectId = source.SubjectId,
                    Task = source.Task,
                    RoomId = source.RoomId,
                    IsPpaReservation = source.IsPpaReservation
                };
                foreach (var assignment in source.TeamAssignments)
                    copy.TeamAssignments.Add(new SessionTeamAssignment
                    {
                        TeamMemberId = assignment.TeamMemberId,
                        Role = assignment.Role,
                        SupportScope = assignment.SupportScope
                    });
                foreach (var participant in source.Participants)
                    copy.Participants.Add(new SessionPupil { PupilId = participant.PupilId });
                draft.Sessions.Add(copy);
            }
        }

        db.TimetableVersions.Add(draft);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(schoolId, actor, "Draft created", nameof(TimetableVersion), draft.Id.ToString(),
            new { draft.Name, CopiedFromVersionId = current?.Id, SessionCount = draft.Sessions.Count }, cancellationToken);
        return draft;
    }

    public async Task<IReadOnlyList<ConflictFinding>> PublishAsync(
        int schoolId,
        int versionId,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var version = await db.TimetableVersions
            .SingleOrDefaultAsync(x => x.Id == versionId && x.SchoolId == schoolId, cancellationToken)
            ?? throw new InvalidOperationException("Timetable version not found.");
        if (version.State != VersionState.Draft)
            throw new InvalidOperationException("Only a draft timetable can be published.");

        var findings = await conflicts.FindAsync(schoolId, versionId, cancellationToken);
        if (findings.Count > 0)
            return findings;

        var publishedVersions = await db.TimetableVersions
            .Where(x => x.SchoolId == schoolId && x.State == VersionState.Published)
            .ToListAsync(cancellationToken);
        foreach (var previous in publishedVersions)
            previous.State = VersionState.Archived;

        version.State = VersionState.Published;
        version.PublishedBy = actor;
        version.PublishedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(schoolId, actor, "Timetable published", nameof(TimetableVersion), version.Id.ToString(),
            new { version.Name, version.PublishedAtUtc }, cancellationToken);
        return [];
    }
}
