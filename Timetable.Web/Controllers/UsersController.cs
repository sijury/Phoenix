using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Models;
using Timetable.Web.Services;

namespace Timetable.Web.Controllers;

[Authorize(Policy = "AdministratorOnly")]
public sealed class UsersController : SchoolControllerBase
{
    private readonly AuditService audit;

    public UsersController(UserManager<AppUser> userManager, AuditService audit) : base(userManager)
    {
        this.audit = audit;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var users = await UserManager.Users
            .Where(x => x.SchoolId == schoolId)
            .OrderBy(x => x.Email)
            .ToListAsync(cancellationToken);
        var rows = new List<UserRowViewModel>();
        foreach (var user in users)
        {
            var userRoles = await UserManager.GetRolesAsync(user);
            rows.Add(new UserRowViewModel(
                user.Id, user.Email ?? "", user.DisplayName, string.Join(", ", userRoles)));
        }
        return View(new UserListViewModel { Users = rows });
    }

    [HttpGet]
    public IActionResult Create() => View(new CreateUserViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateUserViewModel model)
    {
        if (!AppRoles.All.Contains(model.Role, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(model.Role), "Choose a supported role.");
        if (!ModelState.IsValid)
            return View(model);

        var schoolId = await CurrentSchoolIdAsync();
        var email = model.Email.Trim();
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            DisplayName = model.FullName.Trim(),
            EmailConfirmed = true,
            SchoolId = schoolId
        };
        var created = await UserManager.CreateAsync(user, model.TemporaryPassword);
        if (!created.Succeeded)
        {
            foreach (var error in created.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return View(model);
        }

        var roleResult = await UserManager.AddToRoleAsync(user, model.Role);
        if (!roleResult.Succeeded)
        {
            await UserManager.DeleteAsync(user);
            foreach (var error in roleResult.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return View(model);
        }

        await audit.RecordAsync(schoolId, CurrentActor, "User created", nameof(AppUser), user.Id,
            new { user.Email, Role = model.Role });
        TempData["Notice"] = "User created. Share the temporary password securely and ask them to change it.";
        return RedirectToAction(nameof(Index));
    }
}
