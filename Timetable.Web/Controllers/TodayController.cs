using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;
using Timetable.Web.Services;

namespace Timetable.Web.Controllers;

[Authorize(Policy = "CanExport")]
public sealed class TodayController(
    TimetableDbContext db,
    UserManager<AppUser> userManager,
    AuditService audit) : SchoolControllerBase(userManager)
{
    public async Task<IActionResult> Index(DateOnly? date, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var selectedDate = date ?? DateOnly.FromDateTime(DateTime.Today);
        var version = await db.TimetableVersions.AsNoTracking()
            .Where(x => x.SchoolId == schoolId &&
                        (x.State == VersionState.Published || x.State == VersionState.Draft))
            .OrderBy(x => x.State == VersionState.Published ? 0 : 1)
            .ThenByDescending(x => x.PublishedAtUtc ?? x.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        var overrides = await db.DailyOverrides.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.Date == selectedDate)
            .ToListAsync(cancellationToken);
        var sessions = version is null
            ? []
            : await db.TimetableSessions.AsNoTracking()
                .Where(x => x.TimetableVersionId == version.Id && x.Day == selectedDate.DayOfWeek)
                .Include(x => x.Subject)
                .Include(x => x.Room)
                .Include(x => x.TeamAssignments).ThenInclude(x => x.TeamMember)
                .Include(x => x.Participants).ThenInclude(x => x.Pupil).ThenInclude(x => x.HomeClass)
                .OrderBy(x => x.Start)
                .ToListAsync(cancellationToken);
        var availability = await db.TeamMemberAvailabilities.AsNoTracking()
            .Where(x => x.TeamMember.SchoolId == schoolId && x.Day == selectedDate.DayOfWeek)
            .ToListAsync(cancellationToken);
        var teamNames = await db.TeamMembers.AsNoTracking()
            .Where(x => x.SchoolId == schoolId)
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var rows = sessions.Select(session =>
        {
            var absentMemberIds = overrides.Where(x => x.Kind == DailyOverrideKind.TeamMemberAbsent)
                .Select(x => x.TeamMemberId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
            var absentTeam = session.TeamAssignments.Where(x => absentMemberIds.Contains(x.TeamMemberId))
                .Select(x => x.TeamMember.Name).ToList();
            var coveredMemberIds = overrides.Where(x => x.Kind == DailyOverrideKind.CoverAssignment &&
                                                          x.SessionId == session.Id)
                .Select(x => x.TeamMemberId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
            var staff = session.TeamAssignments.Select(x =>
            {
                var cover = overrides.FirstOrDefault(o =>
                    o.Kind == DailyOverrideKind.CoverAssignment &&
                    o.SessionId == session.Id &&
                    o.TeamMemberId == x.TeamMemberId);
                if (cover?.CoverTeamMemberId is int coverId)
                {
                    return teamNames.TryGetValue(coverId, out var coverName)
                        ? $"{coverName} (cover for {x.TeamMember.Name})"
                        : x.TeamMember.Name;
                }
                return x.TeamMember.Name;
            }).ToArray();
            var partTimeUnavailable = session.TeamAssignments.Any(x =>
                availability.Any(rule => rule.TeamMemberId == x.TeamMemberId &&
                                         rule.Start < session.End && session.Start < rule.End));
            var ppaCollision = session.TeamAssignments.Any(x => x.Role == TeamAssignmentRole.Teacher) &&
                              !session.IsPpaReservation &&
                              sessions.Any(other => other.Id != session.Id && other.IsPpaReservation &&
                                  other.TeamAssignments.Any(a => session.TeamAssignments.Any(s => s.TeamMemberId == a.TeamMemberId)) &&
                                  other.Start < session.End && session.Start < other.End);
            var pupilAbsenceIds = overrides.Where(x => x.Kind == DailyOverrideKind.PupilAbsent)
                .Select(x => x.PupilId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
            var absentPupils = session.Participants.Where(x => pupilAbsenceIds.Contains(x.PupilId))
                .Select(x => x.Pupil.DisplayName).ToArray();
            var status = session.IsPpaReservation
                ? "PPA reserved"
                : absentTeam.Count > 0
                    ? $"Staff absent: {string.Join(", ", absentTeam)}"
                    : coveredMemberIds.Count > 0
                        ? "Cover assigned"
                    : partTimeUnavailable
                        ? "Part-time availability conflict"
                        : ppaCollision
                            ? "PPA conflict"
                            : "As planned";
            return new TodaySessionRow(
                session,
                string.Join(", ", staff),
                status,
                string.Join(", ", absentPupils));
        }).ToList();

        return View(new TodayViewModel
        {
            Date = selectedDate,
            Sessions = rows,
            CoverPool = await db.TeamMembers.AsNoTracking()
                .Where(x => x.SchoolId == schoolId && x.IsActive && x.IsCoverPool)
                .OrderBy(x => x.Name).ToListAsync(cancellationToken),
            TeamMembers = await db.TeamMembers.AsNoTracking()
                .Where(x => x.SchoolId == schoolId && x.IsActive)
                .OrderBy(x => x.Name).ToListAsync(cancellationToken),
            Pupils = await db.Pupils.AsNoTracking()
                .Where(x => x.SchoolId == schoolId && x.IsActive)
                .OrderBy(x => x.LastName).ToListAsync(cancellationToken),
            Overrides = overrides
        });
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddOverride(
        DateOnly date,
        DailyOverrideInputViewModel model,
        CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        if (!Enum.IsDefined(model.Kind))
            ModelState.AddModelError(nameof(model.Kind), "Choose a valid daily change type.");
        if (model.Kind == DailyOverrideKind.TeamMemberAbsent && model.TeamMemberId is null)
            ModelState.AddModelError(nameof(model.TeamMemberId), "Select the absent team member.");
        if (model.Kind == DailyOverrideKind.PupilAbsent && model.PupilId is null)
            ModelState.AddModelError(nameof(model.PupilId), "Select the absent pupil.");
        if (model.Kind == DailyOverrideKind.CoverAssignment &&
            (model.TeamMemberId is null || model.CoverTeamMemberId is null || model.SessionId is null))
            ModelState.AddModelError(string.Empty, "Select the absent team member, cover person, and affected session.");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
            return RedirectToAction(nameof(Index), new { date });
        }

        var overrideRow = new DailyOverride
        {
            SchoolId = schoolId,
            Date = date,
            Kind = model.Kind,
            TeamMemberId = model.Kind is DailyOverrideKind.TeamMemberAbsent or DailyOverrideKind.CoverAssignment
                ? model.TeamMemberId
                : null,
            CoverTeamMemberId = model.Kind == DailyOverrideKind.CoverAssignment ? model.CoverTeamMemberId : null,
            PupilId = model.Kind == DailyOverrideKind.PupilAbsent ? model.PupilId : null,
            SessionId = model.Kind == DailyOverrideKind.CoverAssignment ? model.SessionId : null,
            Note = model.Note?.Trim(),
            CreatedBy = CurrentActor
        };
        if (model.TeamMemberId is int memberId &&
            !await db.TeamMembers.AnyAsync(x => x.Id == memberId && x.SchoolId == schoolId && x.IsActive, cancellationToken))
            return BadRequest("Team member does not belong to this school.");
        if (model.CoverTeamMemberId is int coverId &&
            !await db.TeamMembers.AnyAsync(x => x.Id == coverId && x.SchoolId == schoolId && x.IsCoverPool && x.IsActive, cancellationToken))
            return BadRequest("Selected cover person is not an active member of this school's team cover pool.");
        if (model.PupilId is int pupilId &&
            !await db.Pupils.AnyAsync(x => x.Id == pupilId && x.SchoolId == schoolId && x.IsActive, cancellationToken))
            return BadRequest("Pupil does not belong to this school.");
        if (model.SessionId is int sessionId &&
            !await db.TimetableSessions.AnyAsync(
                x => x.Id == sessionId && x.Day == date.DayOfWeek &&
                     x.TimetableVersion.SchoolId == schoolId, cancellationToken))
            return BadRequest("Session does not belong to this school or selected day.");
        if (model.Kind == DailyOverrideKind.CoverAssignment &&
            !await db.SessionTeamAssignments.AnyAsync(
                x => x.SessionId == model.SessionId && x.TeamMemberId == model.TeamMemberId, cancellationToken))
            return BadRequest("The selected absent team member is not assigned to that session.");
        if (model.Kind == DailyOverrideKind.CoverAssignment &&
            model.TeamMemberId == model.CoverTeamMemberId)
            return BadRequest("A cover person cannot cover themselves.");

        db.DailyOverrides.Add(overrideRow);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(schoolId, CurrentActor, "Daily override added", nameof(DailyOverride),
            overrideRow.Id.ToString(), new { overrideRow.Date, overrideRow.Kind, overrideRow.TeamMemberId, overrideRow.PupilId, overrideRow.SessionId },
            cancellationToken);
        TempData["Notice"] = "Temporary change added. The planned timetable remains unchanged.";
        return RedirectToAction(nameof(Index), new { date });
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveOverride(int id, DateOnly date, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var item = await db.DailyOverrides.SingleOrDefaultAsync(
            x => x.Id == id && x.SchoolId == schoolId, cancellationToken);
        if (item is null)
            return NotFound();
        db.DailyOverrides.Remove(item);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(schoolId, CurrentActor, "Daily override removed", nameof(DailyOverride),
            id.ToString(), new { item.Date, item.Kind }, cancellationToken);
        return RedirectToAction(nameof(Index), new { date });
    }
}
