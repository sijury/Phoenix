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
public sealed class ImportExportController(
    TimetableDbContext db,
    UserManager<AppUser> userManager,
    ExcelTimetableService excel,
    AuditService audit) : SchoolControllerBase(userManager)
{
    private const long MaximumUploadBytes = 10 * 1024 * 1024;

    [HttpGet]
    public async Task<IActionResult> Import(CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        return View(new ImportPreviewViewModel
        {
            DraftVersions = await DraftOptionsAsync(schoolId, cancellationToken)
        });
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [RequestSizeLimit(MaximumUploadBytes)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Preview(
        IFormFile? file,
        int versionId,
        bool confirmedAuthority,
        CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var userId = CurrentUserId;
        var model = new ImportPreviewViewModel
        {
            VersionId = versionId,
            ConfirmedAuthority = confirmedAuthority,
            DraftVersions = await DraftOptionsAsync(schoolId, cancellationToken)
        };
        if (!confirmedAuthority)
            model.Errors = ["Confirm that you are authorised to import this workbook and its data."];
        else if (file is null || file.Length == 0)
            model.Errors = ["Choose a workbook to preview."];
        else if (file.Length > MaximumUploadBytes)
            model.Errors = ["Workbook exceeds the 10 MB upload limit."];
        else if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(Path.GetExtension(file.FileName), ".xlsm", StringComparison.OrdinalIgnoreCase))
            model.Errors = ["Only .xlsx and .xlsm workbooks are accepted. Macro code is never executed; export is .xlsx."];
        else
        {
            try
            {
                await using var stream = file.OpenReadStream();
                model = await excel.PreviewAsync(stream, schoolId, versionId, userId, cancellationToken);
                model.ConfirmedAuthority = true;
                model.DraftVersions = await DraftOptionsAsync(schoolId, cancellationToken);
                await audit.RecordAsync(schoolId, CurrentActor, "Excel import previewed", "Workbook",
                    null, new { file.FileName, file.Length, Rows = model.Rows.Count }, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException)
            {
                model.Errors = ["The workbook could not be read. Check that it is a valid, unencrypted Excel workbook."];
            }
        }
        return View("Import", model);
    }

    [HttpPost]
    [Authorize(Policy = "CanSchedule")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Commit(string token, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var userId = CurrentUserId;
        try
        {
            var count = await excel.CommitAsync(token, schoolId, userId, cancellationToken);
            await audit.RecordAsync(schoolId, CurrentActor, "Excel timetable imported", nameof(TimetableVersion),
                null, new { SessionCount = count }, cancellationToken);
            TempData["Notice"] = $"{count} sessions imported into a draft timetable.";
            return RedirectToAction("Index", "Schedule");
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Import));
        }
    }

    [HttpGet]
    public IActionResult DownloadTemplate()
    {
        using var workbook = ExcelTimetableService.CreateTemplate();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return File(stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "Timetable-Import-Template.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> Export(int versionId, CancellationToken cancellationToken)
    {
        var schoolId = await CurrentSchoolIdAsync();
        var version = await db.TimetableVersions.AsNoTracking()
            .Where(x => x.Id == versionId && x.SchoolId == schoolId)
            .Include(x => x.Sessions).ThenInclude(x => x.Subject)
            .Include(x => x.Sessions).ThenInclude(x => x.Room)
            .Include(x => x.Sessions).ThenInclude(x => x.TeamAssignments).ThenInclude(x => x.TeamMember)
            .Include(x => x.Sessions).ThenInclude(x => x.TeamAssignments).ThenInclude(x => x.SupportedPupil)
            .Include(x => x.Sessions).ThenInclude(x => x.Participants).ThenInclude(x => x.Pupil)
            .SingleOrDefaultAsync(cancellationToken);
        if (version is null)
            return NotFound();
        await audit.RecordAsync(schoolId, CurrentActor, "Excel timetable exported",
            nameof(TimetableVersion), version.Id.ToString(), new { version.Name }, cancellationToken);
        return File(ExcelTimetableService.Export(version),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Timetable-{SafeFileName(version.Name)}.xlsx");
    }

    private Task<List<SelectListItem>> DraftOptionsAsync(int schoolId, CancellationToken cancellationToken) =>
        db.TimetableVersions.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.State == VersionState.Draft)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Select(x => new SelectListItem(x.Name, x.Id.ToString()))
            .ToListAsync(cancellationToken);

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        return string.Concat(name.Select(x => invalid.Contains(x) ? '-' : x));
    }
}
