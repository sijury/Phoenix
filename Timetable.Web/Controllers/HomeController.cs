using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;

namespace Timetable.Web.Controllers;

public sealed class HomeController(
    TimetableDbContext db,
    UserManager<AppUser> userManager) : SchoolControllerBase(userManager)
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var school = await db.Schools.AsNoTracking().SingleAsync(x => x.Id == schoolId, cancellationToken);
        var model = new DashboardViewModel
        {
            SchoolName = school.Name,
            ClassCount = await db.Classes.CountAsync(x => x.SchoolId == schoolId && x.IsActive, cancellationToken),
            PupilCount = await db.Pupils.CountAsync(x => x.SchoolId == schoolId && x.IsActive, cancellationToken),
            TeamMemberCount = await db.TeamMembers.CountAsync(x => x.SchoolId == schoolId && x.IsActive, cancellationToken),
            RoomCount = await db.Rooms.CountAsync(x => x.SchoolId == schoolId && x.IsActive, cancellationToken),
            Versions = await db.TimetableVersions.AsNoTracking()
                .Where(x => x.SchoolId == schoolId)
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToListAsync(cancellationToken)
        };
        return View(model);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View();
}
