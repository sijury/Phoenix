using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;
using Timetable.Web.Services;

namespace Timetable.Web.Controllers;

[Authorize(Policy = "CanExport")]
public sealed class ScheduleController(
    TimetableDbContext db,
    UserManager<AppUser> userManager,
    TimetableWorkflowService workflow,
    ConflictDetectionService conflictDetection,
    AuditService audit) : SchoolControllerBase(userManager)
{
    public async Task<IActionResult> Index(int? versionId, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var versions = await db.TimetableVersions.AsNoTracking()
            .Where(x => x.SchoolId == schoolId)
            .OrderByDescending(x => x.State == VersionState.Draft)
            .ThenByDescending(x => x.CreatedAtUtc)
            .ToListAsync(cancellationToken);
        var version = versions.FirstOrDefault(x => x.Id == versionId)
            ?? versions.FirstOrDefault(x => x.State == VersionState.Draft)
            ?? versions.FirstOrDefault(x => x.State == VersionState.Published);
        if (version is null)
            return View("Empty");

        var sessions = await db.TimetableSessions.AsNoTracking()
            .Where(x => x.TimetableVersionId == version.Id)
            .Include(x => x.Subject)
            .Include(x => x.Room)
            .Include(x => x.Participants).ThenInclude(x => x.Pupil).ThenInclude(x => x.HomeClass)
            .Include(x => x.TeamAssignments).ThenInclude(x => x.TeamMember)
            .Include(x => x.TeamAssignments).ThenInclude(x => x.SupportedPupil)
            .OrderBy(x => x.Day).ThenBy(x => x.Start)
            .ToListAsync(cancellationToken);
        var findings = await conflictDetection.FindAsync(schoolId, version.Id, cancellationToken);
        return View(new ScheduleIndexViewModel
        {
            Version = version,
            Versions = versions,
            Sessions = sessions,
            Conflicts = findings
        });
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateDraft(string name, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var safeName = string.IsNullOrWhiteSpace(name)
            ? $"Draft {DateTime.Today:yyyy-MM-dd}"
            : name.Trim();
        if (safeName.Length > 120)
        {
            TempData["Error"] = "Version name must be 120 characters or fewer.";
            return RedirectToAction(nameof(Index));
        }

        var version = await workflow.CreateDraftAsync(schoolId, safeName, CurrentActor, cancellationToken);
        return RedirectToAction(nameof(Index), new { versionId = version.Id });
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Publish(int id, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        try
        {
            var findings = await workflow.PublishAsync(schoolId, id, CurrentActor, cancellationToken);
            if (findings.Count > 0)
                TempData["Error"] = $"Publish blocked: {findings.Count} conflict(s) need attention.";
            else
                TempData["Notice"] = "Draft published. The previous published version is now archived.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { versionId = id });
    }

    [HttpGet]
    [Authorize(Policy = "CanSchedule")]
    public async Task<IActionResult> Create(int versionId, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        if (!await IsDraftAsync(schoolId, versionId, cancellationToken))
            return NotFound();
        return View("Edit", await PopulateOptionsAsync(schoolId, new SessionInputViewModel
        {
            VersionId = versionId,
            Day = DayOfWeek.Monday,
            Start = new TimeOnly(10, 0),
            End = new TimeOnly(10, 45)
        }, cancellationToken));
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SessionInputViewModel model, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        if (!await IsDraftAsync(schoolId, model.VersionId, cancellationToken))
            return NotFound();
        if (model.Day is < DayOfWeek.Monday or > DayOfWeek.Friday)
            ModelState.AddModelError(nameof(model.Day), "Choose a weekday from Monday through Friday.");
        if (!Enum.IsDefined(model.SupportScope))
            ModelState.AddModelError(nameof(model.SupportScope), "Choose a supported TA scope.");
        if (model.Start >= model.End)
            ModelState.AddModelError(nameof(model.End), "End time must be later than start time.");
        if (!model.IsPpaReservation && model.PupilIds.Count == 0)
            ModelState.AddModelError(nameof(model.PupilIds), "Select at least one pupil for a teaching session.");
        if (model.IsPpaReservation && model.PupilIds.Count > 0)
            ModelState.AddModelError(nameof(model.PupilIds), "A PPA reservation cannot have pupil participants.");
        if (model.IsPpaReservation && model.TeacherId is null)
            ModelState.AddModelError(nameof(model.TeacherId), "Assign the teacher whose time is reserved for PPA.");
        if (!ModelState.IsValid)
        {
            await PopulateOptionsAsync(schoolId, model, cancellationToken);
            return View("Edit", model);
        }

        var result = await BuildSessionAsync(schoolId, model, cancellationToken);
        if (result.Error is not null)
        {
            ModelState.AddModelError(string.Empty, result.Error);
            await PopulateOptionsAsync(schoolId, model, cancellationToken);
            return View("Edit", model);
        }

        db.TimetableSessions.Add(result.Session!);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(schoolId, CurrentActor, "Session created", nameof(TimetableSession),
            result.Session!.Id.ToString(), new { result.Session.Day, result.Session.Start, result.Session.End, Subject = result.Session.Subject.Name },
            cancellationToken);
        return RedirectToAction(nameof(Index), new { versionId = model.VersionId });
    }

    [HttpGet]
    [Authorize(Policy = "CanSchedule")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var session = await db.TimetableSessions
            .Include(x => x.TeamAssignments)
            .Include(x => x.Participants)
            .SingleOrDefaultAsync(x => x.Id == id && x.TimetableVersion.SchoolId == schoolId, cancellationToken);
        if (session is null || !await IsDraftAsync(schoolId, session.TimetableVersionId, cancellationToken))
            return NotFound();

        var model = new SessionInputViewModel
        {
            Id = session.Id,
            VersionId = session.TimetableVersionId,
            Day = session.Day,
            Start = session.Start,
            End = session.End,
            SubjectId = session.SubjectId,
            Task = session.Task,
            RoomId = session.RoomId,
            TeacherId = session.TeamAssignments.FirstOrDefault(x => x.Role == TeamAssignmentRole.Teacher)?.TeamMemberId,
            TeachingAssistantIds = session.TeamAssignments
                .Where(x => x.Role == TeamAssignmentRole.TeachingAssistant)
                .Select(x => x.TeamMemberId).ToList(),
            PupilIds = session.Participants.Select(x => x.PupilId).ToList(),
            SupportScope = session.TeamAssignments
                .FirstOrDefault(x => x.Role == TeamAssignmentRole.TeachingAssistant)?.SupportScope
                ?? SupportScope.SharedGroup,
            SupportPupilId = session.TeamAssignments
                .FirstOrDefault(x => x.Role == TeamAssignmentRole.TeachingAssistant)?.SupportedPupilId,
            IsPpaReservation = session.IsPpaReservation
        };
        await PopulateOptionsAsync(schoolId, model, cancellationToken);
        return View(model);
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, SessionInputViewModel model, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var existing = await db.TimetableSessions
            .Include(x => x.Subject)
            .Include(x => x.Room)
            .Include(x => x.TeamAssignments)
            .ThenInclude(x => x.TeamMember)
            .Include(x => x.Participants)
            .ThenInclude(x => x.Pupil)
            .SingleOrDefaultAsync(x => x.Id == id && x.TimetableVersion.SchoolId == schoolId, cancellationToken);
        if (existing is null || existing.Id != model.Id ||
            !await IsDraftAsync(schoolId, existing.TimetableVersionId, cancellationToken))
            return NotFound();
        if (existing.TimetableVersionId != model.VersionId)
            return BadRequest();
        if (model.Day is < DayOfWeek.Monday or > DayOfWeek.Friday)
            ModelState.AddModelError(nameof(model.Day), "Choose a weekday from Monday through Friday.");
        if (!Enum.IsDefined(model.SupportScope))
            ModelState.AddModelError(nameof(model.SupportScope), "Choose a supported TA scope.");
        if (model.Start >= model.End)
            ModelState.AddModelError(nameof(model.End), "End time must be later than start time.");
        if (!model.IsPpaReservation && model.PupilIds.Count == 0)
            ModelState.AddModelError(nameof(model.PupilIds), "Select at least one pupil for a teaching session.");
        if (model.IsPpaReservation && model.PupilIds.Count > 0)
            ModelState.AddModelError(nameof(model.PupilIds), "A PPA reservation cannot have pupil participants.");
        if (model.IsPpaReservation && model.TeacherId is null)
            ModelState.AddModelError(nameof(model.TeacherId), "Assign the teacher whose time is reserved for PPA.");
        if (!ModelState.IsValid)
        {
            await PopulateOptionsAsync(schoolId, model, cancellationToken);
            return View(model);
        }

        var result = await BuildSessionAsync(schoolId, model, cancellationToken);
        if (result.Error is not null)
        {
            ModelState.AddModelError(string.Empty, result.Error);
            await PopulateOptionsAsync(schoolId, model, cancellationToken);
            return View(model);
        }

        var before = new
        {
            existing.Day,
            existing.Start,
            existing.End,
            Subject = existing.Subject.Name,
            existing.Task,
            Room = existing.Room?.Name,
            Team = existing.TeamAssignments.Select(x => x.TeamMember.Name).ToArray(),
            Pupils = existing.Participants.Select(x => x.Pupil.DisplayName).ToArray()
        };
        existing.Day = result.Session!.Day;
        existing.Start = result.Session.Start;
        existing.End = result.Session.End;
        existing.SubjectId = result.Session.SubjectId;
        existing.Task = result.Session.Task;
        existing.RoomId = result.Session.RoomId;
        existing.IsPpaReservation = result.Session.IsPpaReservation;
        db.SessionTeamAssignments.RemoveRange(existing.TeamAssignments);
        db.SessionPupils.RemoveRange(existing.Participants);
        existing.TeamAssignments = result.Session.TeamAssignments;
        existing.Participants = result.Session.Participants;
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(schoolId, CurrentActor, "Session updated", nameof(TimetableSession),
            existing.Id.ToString(), new
            {
                Before = before,
                After = new
                {
                    existing.Day,
                    existing.Start,
                    existing.End,
                    Subject = result.Session.Subject.Name,
                    existing.Task,
                    Room = result.Session.Room?.Name,
                    TeamMemberIds = result.Session.TeamAssignments.Select(x => x.TeamMemberId).ToArray(),
                    PupilIds = result.Session.Participants.Select(x => x.PupilId).ToArray()
                }
            },
            cancellationToken);
        return RedirectToAction(nameof(Index), new { versionId = model.VersionId });
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var session = await db.TimetableSessions
            .Include(x => x.Subject)
            .Include(x => x.Room)
            .Include(x => x.TeamAssignments).ThenInclude(x => x.TeamMember)
            .Include(x => x.Participants).ThenInclude(x => x.Pupil)
            .SingleOrDefaultAsync(x => x.Id == id && x.TimetableVersion.SchoolId == schoolId, cancellationToken);
        if (session is null || !await IsDraftAsync(schoolId, session.TimetableVersionId, cancellationToken))
            return NotFound();
        db.TimetableSessions.Remove(session);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(schoolId, CurrentActor, "Session deleted", nameof(TimetableSession),
            session.Id.ToString(), new
            {
                session.Day,
                session.Start,
                session.End,
                Subject = session.Subject.Name,
                session.Task,
                Room = session.Room?.Name,
                Pupils = session.Participants.Select(x => x.Pupil.DisplayName).ToArray()
            }, cancellationToken);
        return RedirectToAction(nameof(Index), new { versionId = session.TimetableVersionId });
    }

    private Task<bool> IsDraftAsync(int schoolId, int versionId, CancellationToken cancellationToken) =>
        db.TimetableVersions.AnyAsync(
            x => x.Id == versionId && x.SchoolId == schoolId && x.State == VersionState.Draft,
            cancellationToken);

    private async Task<SessionInputViewModel> PopulateOptionsAsync(
        int schoolId,
        SessionInputViewModel model,
        CancellationToken cancellationToken)
    {
        model.Subjects = await db.Subjects.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .OrderBy(x => x.Name)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString(), x.Id == model.SubjectId))
            .ToListAsync(cancellationToken);
        model.Rooms = await db.Rooms.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .OrderBy(x => x.Name)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString(), x.Id == model.RoomId))
            .ToListAsync(cancellationToken);
        model.Teachers = await db.TeamMembers.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive && !x.IsCoverPool && x.Type == TeamMemberType.Teacher)
            .OrderBy(x => x.Name)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString(), x.Id == model.TeacherId))
            .ToListAsync(cancellationToken);
        var selectedAssistants = model.TeachingAssistantIds.ToHashSet();
        model.TeachingAssistants = await db.TeamMembers.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive && !x.IsCoverPool && x.Type == TeamMemberType.TeachingAssistant)
            .OrderBy(x => x.Name)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString(), selectedAssistants.Contains(x.Id)))
            .ToListAsync(cancellationToken);
        var selectedPupils = model.PupilIds.ToHashSet();
        model.Pupils = await db.Pupils.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .Include(x => x.HomeClass)
            .OrderBy(x => x.HomeClass.Name).ThenBy(x => x.LastName)
            .Select(x => new SelectListItem($"{x.DisplayName} — {x.HomeClass.Name}", x.Id.ToString(), selectedPupils.Contains(x.Id)))
            .ToListAsync(cancellationToken);
        model.SupportPupils = await db.Pupils.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .OrderBy(x => x.HomeClass.Name).ThenBy(x => x.LastName)
            .Select(x => new SelectListItem($"{x.DisplayName} — {x.HomeClass.Name}", x.Id.ToString(), x.Id == model.SupportPupilId))
            .ToListAsync(cancellationToken);
        return model;
    }

    private async Task<(TimetableSession? Session, string? Error)> BuildSessionAsync(
        int schoolId,
        SessionInputViewModel model,
        CancellationToken cancellationToken)
    {
        var subject = await db.Subjects.SingleOrDefaultAsync(
            x => x.Id == model.SubjectId && x.SchoolId == schoolId && x.IsActive, cancellationToken);
        if (subject is null)
            return (null, "Choose an active subject belonging to this school.");
        var room = model.RoomId is null ? null : await db.Rooms.SingleOrDefaultAsync(
            x => x.Id == model.RoomId && x.SchoolId == schoolId && x.IsActive, cancellationToken);
        if (model.RoomId is not null && room is null)
            return (null, "Choose an active room belonging to this school.");

        var assignments = new List<SessionTeamAssignment>();
        if (model.TeacherId is not null)
        {
            var teacher = await db.TeamMembers.SingleOrDefaultAsync(
                x => x.Id == model.TeacherId && x.SchoolId == schoolId && x.IsActive &&
                     !x.IsCoverPool && x.Type == TeamMemberType.Teacher, cancellationToken);
            if (teacher is null)
                return (null, "Choose an active teacher belonging to this school.");
            assignments.Add(new SessionTeamAssignment { TeamMemberId = teacher.Id, Role = TeamAssignmentRole.Teacher });
        }

        var requestedAssistantIds = model.TeachingAssistantIds.Distinct().ToArray();
        var assistants = await db.TeamMembers
            .Where(x => requestedAssistantIds.Contains(x.Id) && x.SchoolId == schoolId && x.IsActive &&
                        !x.IsCoverPool && x.Type == TeamMemberType.TeachingAssistant)
            .ToListAsync(cancellationToken);
        if (assistants.Count != requestedAssistantIds.Length)
            return (null, "One or more selected teaching assistants are not available for this school.");
        assignments.AddRange(assistants.Select(x => new SessionTeamAssignment
        {
            TeamMemberId = x.Id,
            Role = TeamAssignmentRole.TeachingAssistant,
            SupportScope = model.SupportScope,
            SupportedPupilId = model.SupportPupilId
        }));

        var requestedPupilIds = model.PupilIds.Distinct().ToArray();
        var pupils = await db.Pupils.Where(x => requestedPupilIds.Contains(x.Id) &&
                                                x.SchoolId == schoolId && x.IsActive)
            .ToListAsync(cancellationToken);
        if (pupils.Count != requestedPupilIds.Length)
            return (null, "One or more selected pupils are not available for this school.");
        var requiresIndividualTarget = model.SupportScope is
            SupportScope.PupilSpecificOneToOne or SupportScope.PupilSpecificTwoToOne;
        if (requiresIndividualTarget &&
            (model.SupportPupilId is null || !requestedPupilIds.Contains(model.SupportPupilId.Value)))
            return (null, "Choose the supported pupil from the participants in this session.");
        if (model.SupportScope == SupportScope.PupilSpecificOneToOne && assistants.Count != 1)
            return (null, "Pupil-specific 1:1 support requires exactly one teaching assistant.");
        if (model.SupportScope == SupportScope.PupilSpecificTwoToOne && assistants.Count != 2)
            return (null, "Pupil-specific 2:1 support requires exactly two teaching assistants.");
        if (!requiresIndividualTarget)
            model.SupportPupilId = null;

        return (new TimetableSession
        {
            TimetableVersionId = model.VersionId,
            Day = model.Day,
            Start = model.Start,
            End = model.End,
            SubjectId = subject.Id,
            Subject = subject,
            Task = model.Task?.Trim() ?? "",
            RoomId = room?.Id,
            Room = room,
            IsPpaReservation = model.IsPpaReservation,
            TeamAssignments = assignments,
            Participants = pupils.Select(x => new SessionPupil { PupilId = x.Id }).ToList()
        }, null);
    }
}
