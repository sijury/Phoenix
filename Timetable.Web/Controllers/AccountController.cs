using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;
using Timetable.Web.Services;

namespace Timetable.Web.Controllers;

public sealed class AccountController(
    TimetableDbContext db,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    AuditService audit) : Controller
{
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Setup()
    {
        if (await userManager.Users.AnyAsync())
            return RedirectToAction(nameof(Login));
        return View(new SetupAdminViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Setup(SetupAdminViewModel model)
    {
        if (await userManager.Users.AnyAsync())
            return RedirectToAction(nameof(Login));
        if (!ModelState.IsValid)
            return View(model);

        var school = await db.Schools.OrderBy(x => x.Id).FirstOrDefaultAsync();
        if (school is null)
            return Problem("The local fictional school seed has not been created.");

        var user = new AppUser
        {
            UserName = model.Email.Trim(),
            Email = model.Email.Trim(),
            DisplayName = model.FullName.Trim(),
            EmailConfirmed = true,
            SchoolId = school.Id
        };
        var created = await userManager.CreateAsync(user, model.Password);
        if (!created.Succeeded)
        {
            AddIdentityErrors(created);
            return View(model);
        }

        var roleResult = await userManager.AddToRoleAsync(user, AppRoles.Administrator);
        if (!roleResult.Succeeded)
        {
            await userManager.DeleteAsync(user);
            AddIdentityErrors(roleResult);
            return View(model);
        }

        await audit.RecordAsync(school.Id, model.Email, "Initial administrator created", nameof(AppUser), user.Id,
            new { Role = AppRoles.Administrator });
        await signInManager.SignInAsync(user, isPersistent: false);
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null) =>
        View(new LoginViewModel { ReturnUrl = returnUrl });

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        var result = await signInManager.PasswordSignInAsync(
            model.Email.Trim(), model.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.Succeeded)
            return Url.IsLocalUrl(model.ReturnUrl)
                ? LocalRedirect(model.ReturnUrl!)
                : RedirectToAction("Index", "Home");

        ModelState.AddModelError(string.Empty, "Sign-in failed. Check your email and password.");
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [Authorize]
    [HttpGet]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);
        var user = await userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();
        var result = await userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return View(model);
        }

        await signInManager.RefreshSignInAsync(user);
        if (user.SchoolId is int schoolId)
            await audit.RecordAsync(schoolId, user.Email, "Password changed", nameof(AppUser), user.Id);
        TempData["Notice"] = "Password changed.";
        return RedirectToAction("Index", "Home");
    }

    [AllowAnonymous]
    public IActionResult Denied() => View();

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);
    }
}
