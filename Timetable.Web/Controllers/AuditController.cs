using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;

namespace Timetable.Web.Controllers;

[Authorize(Policy = "AdministratorOnly")]
public sealed class AuditController(
    TimetableDbContext db,
    UserManager<AppUser> userManager) : SchoolControllerBase(userManager)
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var entries = await db.AuditLog.AsNoTracking()
            .Where(x => x.SchoolId == schoolId)
            .OrderByDescending(x => x.OccurredAtUtc)
            .Take(250)
            .ToListAsync(cancellationToken);
        return View(entries);
    }
}
