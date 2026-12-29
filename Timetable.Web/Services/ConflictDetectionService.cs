using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;

namespace Timetable.Web.Services;

public sealed record ConflictFinding(
    string Kind,
    string Resource,
    string Message,
    int FirstSessionId,
    int? SecondSessionId);

public sealed class ConflictDetectionService(TimetableDbContext db)
{
    public async Task<IReadOnlyList<ConflictFinding>> FindAsync(
        int schoolId,
        int versionId,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<TimetableSession>? pendingSessions = null)
    {
        var sessions = await db.TimetableSessions
            .AsNoTracking()
            .Where(x => x.TimetableVersionId == versionId &&
                        x.TimetableVersion.SchoolId == schoolId)
            .Include(x => x.Subject)
            .Include(x => x.Room)
            .Include(x => x.Participants).ThenInclude(x => x.Pupil)
            .Include(x => x.TeamAssignments).ThenInclude(x => x.TeamMember)
            .OrderBy(x => x.Day).ThenBy(x => x.Start)
            .ToListAsync(cancellationToken);
        if (pendingSessions is not null)
            sessions.AddRange(pendingSessions);
        if (sessions.Count == 0)
            return
            [
                new ConflictFinding(
                    "Empty timetable",
                    $"Version {versionId}",
                    "A timetable with no sessions cannot be published.",
                    0,
                    null)
            ];
        var availabilityRules = await db.TeamMemberAvailabilities
            .AsNoTracking()
            .Where(x => x.TeamMember.SchoolId == schoolId)
            .Include(x => x.TeamMember)
            .ToListAsync(cancellationToken);

        var findings = new List<ConflictFinding>();
        for (var i = 0; i < sessions.Count; i++)
        {
            var first = sessions[i];
            if (first.Start >= first.End)
            {
                findings.Add(new ConflictFinding(
                    "Invalid time",
                    first.Subject.Name,
                    $"{first.Subject.Name} on {first.Day} ends at or before it starts.",
                    first.Id,
                    null));
                continue;
            }

            foreach (var unavailable in availabilityRules.Where(x =>
                         x.Day == first.Day &&
                         x.Start < first.End &&
                         first.Start < x.End &&
                         first.TeamAssignments.Any(a => a.TeamMemberId == x.TeamMemberId)))
            {
                findings.Add(new ConflictFinding(
                    "Availability",
                    unavailable.TeamMember.Name,
                    $"{unavailable.TeamMember.Name} is unavailable during {first.Day} {first.Start:HH:mm}-{first.End:HH:mm}" +
                    (string.IsNullOrWhiteSpace(unavailable.Note) ? "." : $": {unavailable.Note}"),
                    first.Id,
                    null));
            }

            for (var j = i + 1; j < sessions.Count; j++)
            {
                var second = sessions[j];
                if (first.Day != second.Day || first.Start >= second.End || second.Start >= first.End)
                    continue;

                var sharedPupils = first.Participants.Select(x => x.PupilId)
                    .Intersect(second.Participants.Select(x => x.PupilId))
                    .ToHashSet();
                foreach (var pupilId in sharedPupils)
                {
                    var pupil = first.Participants.First(x => x.PupilId == pupilId).Pupil.DisplayName;
                    findings.Add(new ConflictFinding(
                        "Pupil",
                        pupil,
                        $"{pupil} is booked in overlapping sessions on {first.Day}: {first.Subject.Name} and {second.Subject.Name}.",
                        first.Id,
                        second.Id));
                }

                if (first.RoomId is not null && first.RoomId == second.RoomId)
                {
                    findings.Add(new ConflictFinding(
                        "Room",
                        first.Room!.Name,
                        $"{first.Room.Name} is booked for overlapping {first.Subject.Name} and {second.Subject.Name} sessions on {first.Day}.",
                        first.Id,
                        second.Id));
                }

                var sharedStaff = first.TeamAssignments.Select(x => x.TeamMemberId)
                    .Intersect(second.TeamAssignments.Select(x => x.TeamMemberId))
                    .ToHashSet();
                foreach (var teamMemberId in sharedStaff)
                {
                    var member = first.TeamAssignments.First(x => x.TeamMemberId == teamMemberId).TeamMember.Name;
                    findings.Add(new ConflictFinding(
                        "Team member",
                        member,
                        $"{member} is assigned to overlapping {first.Subject.Name} and {second.Subject.Name} sessions on {first.Day}.",
                        first.Id,
                        second.Id));
                }
            }
        }

        return findings;
    }
}
