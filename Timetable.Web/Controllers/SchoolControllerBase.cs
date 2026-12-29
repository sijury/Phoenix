using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Timetable.Web.Models;

namespace Timetable.Web.Controllers;

public abstract class SchoolControllerBase(UserManager<AppUser> userManager) : Controller
{
    protected UserManager<AppUser> UserManager => userManager;

    protected async Task<int> CurrentSchoolIdAsync()
    {
        var userId = userManager.GetUserId(User);
        if (userId is null)
            throw new InvalidOperationException("The signed-in user has no identity.");

        var user = await userManager.FindByIdAsync(userId);
        return user?.SchoolId
            ?? throw new InvalidOperationException("The signed-in user is not assigned to a school.");
    }

    protected string CurrentActor => User.Identity?.Name ?? "Unknown user";
    protected string CurrentUserId => userManager.GetUserId(User)
        ?? throw new InvalidOperationException("The signed-in user has no identity.");
}
