using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;
using Timetable.Web.Services;

namespace Timetable.Web.Controllers;

[Authorize(Policy = "CanSchedule")]
public sealed class SetupController(
    TimetableDbContext db,
    UserManager<AppUser> userManager,
    AuditService audit) : SchoolControllerBase(userManager)
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        return View(new SchoolSetupViewModel
        {
            Classes = await db.Classes.AsNoTracking().Where(x => x.SchoolId == schoolId)
                .Include(x => x.ClassTeacher).OrderBy(x => x.Name).ToListAsync(cancellationToken),
            TeamMembers = await db.TeamMembers.AsNoTracking().Where(x => x.SchoolId == schoolId)
                .OrderBy(x => x.Name).ToListAsync(cancellationToken),
            Pupils = await db.Pupils.AsNoTracking().Where(x => x.SchoolId == schoolId)
                .Include(x => x.HomeClass).OrderBy(x => x.HomeClass.Name).ThenBy(x => x.LastName)
                .ToListAsync(cancellationToken),
            Rooms = await db.Rooms.AsNoTracking().Where(x => x.SchoolId == schoolId)
                .OrderBy(x => x.Name).ToListAsync(cancellationToken),
            Subjects = await db.Subjects.AsNoTracking().Where(x => x.SchoolId == schoolId)
                .OrderBy(x => x.Name).ToListAsync(cancellationToken),
            ClassChoices = await db.Classes.AsNoTracking()
                .Where(x => x.SchoolId == schoolId && x.IsActive)
                .OrderBy(x => x.Name).Select(x => new SelectListItem(x.Name, x.Id.ToString()))
                .ToListAsync(cancellationToken),
            TeacherChoices = await db.TeamMembers.AsNoTracking()
                .Where(x => x.SchoolId == schoolId && x.IsActive && x.Type == TeamMemberType.Teacher && !x.IsCoverPool)
                .OrderBy(x => x.Name).Select(x => new SelectListItem(x.Name, x.Id.ToString()))
                .ToListAsync(cancellationToken)
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ReferenceCreateViewModel model, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        if (model.Kind is not ("Class" or "TeamMember" or "Pupil" or "Room" or "Subject"))
            ModelState.AddModelError(nameof(model.Kind), "Choose a supported record type.");
        if (model.Kind == "Pupil")
        {
            if (string.IsNullOrWhiteSpace(model.FirstName))
                ModelState.AddModelError(nameof(model.FirstName), "Enter the pupil's first name.");
            if (string.IsNullOrWhiteSpace(model.LastName))
                ModelState.AddModelError(nameof(model.LastName), "Enter the pupil's last name.");
            if (model.HomeClassId is null ||
                !await db.Classes.AnyAsync(x => x.Id == model.HomeClassId && x.SchoolId == schoolId && x.IsActive, cancellationToken))
                ModelState.AddModelError(nameof(model.HomeClassId), "Select an active home class from this school.");
        }
        else if (string.IsNullOrWhiteSpace(model.Name))
        {
            ModelState.AddModelError(nameof(model.Name), "Enter a name.");
        }
        if (model.Kind == "Class" && model.ClassTeacherId is int teacherId &&
            !await db.TeamMembers.AnyAsync(x => x.Id == teacherId && x.SchoolId == schoolId &&
                x.Type == TeamMemberType.Teacher && x.IsActive, cancellationToken))
            ModelState.AddModelError(nameof(model.ClassTeacherId), "Choose an active teacher from this school.");
        if (model.AddPartTimeAvailability && model.Kind != "TeamMember")
            ModelState.AddModelError(nameof(model.AddPartTimeAvailability), "Part-time availability belongs to a team member.");
        if (model.AddPartTimeAvailability && model.AvailabilityStart >= model.AvailabilityEnd)
            ModelState.AddModelError(nameof(model.AvailabilityEnd), "Unavailable end time must be later than start time.");
        if (!string.IsNullOrWhiteSpace(model.Colour) &&
            !System.Text.RegularExpressions.Regex.IsMatch(model.Colour.Trim(), "^#[0-9a-fA-F]{6}$"))
            ModelState.AddModelError(nameof(model.Colour), "Use a six-digit HTML colour such as #D9EAD3.");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));
            return RedirectToAction(nameof(Index));
        }

        var name = model.Name.Trim();
        string entityType;
        int entityId;
        switch (model.Kind)
        {
            case "Class":
                if (await db.Classes.AnyAsync(x => x.SchoolId == schoolId && x.Name == name, cancellationToken))
                    return Duplicate();
                var schoolClass = new SchoolClass
                {
                    SchoolId = schoolId, Name = name, Colour = NormalizeColour(model.Colour), ClassTeacherId = model.ClassTeacherId
                };
                db.Classes.Add(schoolClass);
                await db.SaveChangesAsync(cancellationToken);
                entityType = nameof(SchoolClass);
                entityId = schoolClass.Id;
                break;
            case "TeamMember":
                if (await db.TeamMembers.AnyAsync(x => x.SchoolId == schoolId && x.Name == name, cancellationToken))
                    return Duplicate();
                var member = new TeamMember
                {
                    SchoolId = schoolId,
                    Name = name,
                    Type = model.TeamMemberType,
                    IsCoverPool = model.IsCoverPool,
                    Initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Select(x => char.ToUpperInvariant(x[0])))
                };
                db.TeamMembers.Add(member);
                await db.SaveChangesAsync(cancellationToken);
                if (model.AddPartTimeAvailability)
                {
                    db.TeamMemberAvailabilities.Add(new TeamMemberAvailability
                    {
                        TeamMemberId = member.Id,
                        Day = model.AvailabilityDay,
                        Start = model.AvailabilityStart,
                        End = model.AvailabilityEnd,
                        Kind = AvailabilityKind.PartTimeUnavailable,
                        Note = "Part-time availability"
                    });
                    await db.SaveChangesAsync(cancellationToken);
                }
                entityType = nameof(TeamMember);
                entityId = member.Id;
                break;
            case "Pupil":
                var firstName = model.FirstName.Trim();
                var lastName = model.LastName.Trim();
                if (await db.Pupils.AnyAsync(x => x.SchoolId == schoolId &&
                                                  x.FirstName == firstName && x.LastName == lastName, cancellationToken))
                    return Duplicate();
                var pupil = new Pupil
                {
                    SchoolId = schoolId, FirstName = firstName, LastName = lastName, HomeClassId = model.HomeClassId!.Value
                };
                db.Pupils.Add(pupil);
                await db.SaveChangesAsync(cancellationToken);
                entityType = nameof(Pupil);
                entityId = pupil.Id;
                break;
            case "Room":
                if (await db.Rooms.AnyAsync(x => x.SchoolId == schoolId && x.Name == name, cancellationToken))
                    return Duplicate();
                var room = new Room
                {
                    SchoolId = schoolId, Name = name, Type = model.RoomType?.Trim(), Capacity = model.Capacity
                };
                db.Rooms.Add(room);
                await db.SaveChangesAsync(cancellationToken);
                entityType = nameof(Room);
                entityId = room.Id;
                break;
            default:
                if (await db.Subjects.AnyAsync(x => x.SchoolId == schoolId && x.Name == name, cancellationToken))
                    return Duplicate();
                var subject = new Subject
                {
                    SchoolId = schoolId, Name = name, Colour = NormalizeColour(model.Colour)
                };
                db.Subjects.Add(subject);
                await db.SaveChangesAsync(cancellationToken);
                entityType = nameof(Subject);
                entityId = subject.Id;
                break;
        }

        await audit.RecordAsync(schoolId, CurrentActor, "Reference data created", entityType,
            entityId.ToString(), new { model.Kind, Name = model.Kind == "Pupil" ? $"{model.FirstName} {model.LastName}" : name },
            cancellationToken);
        TempData["Notice"] = $"{model.Kind} added.";
        return RedirectToAction(nameof(Index));

        IActionResult Duplicate()
        {
            TempData["Error"] = "A record with that name already exists.";
            return RedirectToAction(nameof(Index));
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(string kind, int id, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var entityName = kind switch
        {
            "Class" => "Home class",
            "TeamMember" => "Team member",
            "Pupil" => "Pupil",
            "Room" => "Room",
            "Subject" => "Subject",
            _ => null
        };
        if (entityName is null)
            return BadRequest("Unsupported reference data type.");
        var found = kind switch
        {
            "Class" => await DeactivateClassAsync(schoolId, id, cancellationToken),
            "TeamMember" => await DeactivateTeamMemberAsync(schoolId, id, cancellationToken),
            "Pupil" => await DeactivatePupilAsync(schoolId, id, cancellationToken),
            "Room" => await DeactivateRoomAsync(schoolId, id, cancellationToken),
            "Subject" => await DeactivateSubjectAsync(schoolId, id, cancellationToken),
            _ => false
        };
        if (!found)
            return NotFound();
        await audit.RecordAsync(schoolId, CurrentActor, "Reference data deactivated", entityName,
            id.ToString(), null, cancellationToken);
        TempData["Notice"] = $"{entityName} deactivated. Historical timetable links are preserved.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> DeactivateClassAsync(int schoolId, int id, CancellationToken ct)
    {
        var entity = await db.Classes.SingleOrDefaultAsync(x => x.Id == id && x.SchoolId == schoolId, ct);
        if (entity is null) return false;
        entity.IsActive = false;
        await db.SaveChangesAsync(ct);
        return true;
    }
    private async Task<bool> DeactivateTeamMemberAsync(int schoolId, int id, CancellationToken ct)
    {
        var entity = await db.TeamMembers.SingleOrDefaultAsync(x => x.Id == id && x.SchoolId == schoolId, ct);
        if (entity is null) return false;
        entity.IsActive = false;
        await db.SaveChangesAsync(ct);
        return true;
    }
    private async Task<bool> DeactivatePupilAsync(int schoolId, int id, CancellationToken ct)
    {
        var entity = await db.Pupils.SingleOrDefaultAsync(x => x.Id == id && x.SchoolId == schoolId, ct);
        if (entity is null) return false;
        entity.IsActive = false;
        await db.SaveChangesAsync(ct);
        return true;
    }
    private async Task<bool> DeactivateRoomAsync(int schoolId, int id, CancellationToken ct)
    {
        var entity = await db.Rooms.SingleOrDefaultAsync(x => x.Id == id && x.SchoolId == schoolId, ct);
        if (entity is null) return false;
        entity.IsActive = false;
        await db.SaveChangesAsync(ct);
        return true;
    }
    private async Task<bool> DeactivateSubjectAsync(int schoolId, int id, CancellationToken ct)
    {
        var entity = await db.Subjects.SingleOrDefaultAsync(x => x.Id == id && x.SchoolId == schoolId, ct);
        if (entity is null) return false;
        entity.IsActive = false;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static string? NormalizeColour(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var colour = value.Trim();
        return System.Text.RegularExpressions.Regex.IsMatch(colour, "^#[0-9a-fA-F]{6}$") ? colour : null;
    }
}
