using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Timetable.Web.Data;
using Timetable.Web.Models;

namespace Timetable.Web.Services;

public sealed class ExcelTimetableService(
    TimetableDbContext db,
    ConflictDetectionService conflictDetection,
    IMemoryCache cache)
{
    private static readonly string[] RequiredHeaders =
        ["Day", "Start", "End", "Lesson", "Task", "Room", "Teacher", "TA 1", "TA 2",
         "TA 1 Scope", "TA 1 Pupil", "TA 2 Scope", "TA 2 Pupil", "Pupils"];
    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(20);

    public async Task<ImportPreviewViewModel> PreviewAsync(
        Stream file,
        int schoolId,
        int versionId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        var result = new ImportPreviewViewModel
        {
            VersionId = versionId,
            DraftVersions = []
        };
        var version = await db.TimetableVersions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == versionId && x.SchoolId == schoolId, cancellationToken);
        if (version is null || version.State != VersionState.Draft)
        {
            result.Errors = ["Choose a draft timetable belonging to this school."];
            return result;
        }

        using var workbook = new XLWorkbook(file);
        var worksheet = workbook.Worksheets.FirstOrDefault(x =>
            string.Equals(x.Name, "Sessions", StringComparison.OrdinalIgnoreCase));
        if (worksheet is null)
        {
            result.Errors = ["The workbook must contain a worksheet named 'Sessions'."];
            return result;
        }

        var headerRow = worksheet.Row(1);
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
        {
            var header = cell.GetString().Trim();
            if (header.Length > 0 && !columns.TryAdd(header, cell.Address.ColumnNumber))
                result.Errors = result.Errors.Append($"Duplicate column heading '{header}'.").ToArray();
        }
        foreach (var required in RequiredHeaders)
        {
            if (!columns.ContainsKey(required))
                result.Errors = result.Errors.Append($"Missing required column '{required}'.").ToArray();
        }
        if (result.Errors.Count > 0)
            return result;

        var subjects = await db.Subjects.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .ToDictionaryAsync(x => x.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var rooms = await db.Rooms.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .ToDictionaryAsync(x => x.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var teamMembers = await db.TeamMembers.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .ToDictionaryAsync(x => x.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var pupils = await db.Pupils.AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.IsActive)
            .ToDictionaryAsync(x => x.DisplayName, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow > 5001)
        {
            result.Errors = ["The Sessions worksheet exceeds the 5,000-row import limit."];
            return result;
        }
        var mappedSessions = new List<TimetableSession>();
        var displayRows = new List<ImportPreviewRowViewModel>();
        for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = worksheet.Row(rowNumber);
            if (!row.CellsUsed().Any())
                continue;

            var dayText = Get(row, columns, "Day");
            var startText = Get(row, columns, "Start");
            var endText = Get(row, columns, "End");
            var lessonText = Get(row, columns, "Lesson");
            var taskText = Get(row, columns, "Task");
            var roomText = Get(row, columns, "Room");
            var teacherText = Get(row, columns, "Teacher");
            var ta1Text = Get(row, columns, "TA 1");
            var ta2Text = Get(row, columns, "TA 2");
            var ta1ScopeText = Get(row, columns, "TA 1 Scope");
            var ta1PupilText = Get(row, columns, "TA 1 Pupil");
            var ta2ScopeText = Get(row, columns, "TA 2 Scope");
            var ta2PupilText = Get(row, columns, "TA 2 Pupil");
            var pupilText = Get(row, columns, "Pupils");
            var rowErrors = new List<string>();
            var dayValid = Enum.TryParse<DayOfWeek>(dayText, true, out var day) &&
                           day is >= DayOfWeek.Monday and <= DayOfWeek.Friday &&
                           string.Equals(dayText, day.ToString(), StringComparison.OrdinalIgnoreCase);
            if (!dayValid)
                rowErrors.Add($"Row {rowNumber}: Day must be Monday through Friday.");
            var startValid = TryParseTime(row.Cell(columns["Start"]), out var start);
            var endValid = TryParseTime(row.Cell(columns["End"]), out var end);
            if (!startValid || !endValid || (startValid && endValid && start >= end))
                rowErrors.Add($"Row {rowNumber}: Start and End must be valid times and End must be later.");
            if (!subjects.TryGetValue(lessonText, out var subject))
                rowErrors.Add($"Row {rowNumber}: Unknown lesson '{lessonText}'.");
            Room? room = null;
            if (roomText.Length > 0 && !rooms.TryGetValue(roomText, out room))
                rowErrors.Add($"Row {rowNumber}: Unknown room '{roomText}'.");

            var participantList = new List<Pupil>();
            foreach (var pupilName in pupilText.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (!pupils.TryGetValue(pupilName, out var pupil))
                    rowErrors.Add($"Row {rowNumber}: Unknown pupil '{pupilName}'.");
                else
                    participantList.Add(pupil);
            }
            if (participantList.Select(x => x.Id).Distinct().Count() != participantList.Count)
                rowErrors.Add($"Row {rowNumber}: A pupil is listed more than once in the same session.");
            var assignedTeam = new List<(TeamMember Member, TeamAssignmentRole Role, SupportScope? Scope, int? SupportedPupilId)>();
            AddTeam(teacherText, TeamMemberType.Teacher, TeamAssignmentRole.Teacher, "Teacher", "", "");
            AddTeam(ta1Text, TeamMemberType.TeachingAssistant, TeamAssignmentRole.TeachingAssistant, "TA 1", ta1ScopeText, ta1PupilText);
            AddTeam(ta2Text, TeamMemberType.TeachingAssistant, TeamAssignmentRole.TeachingAssistant, "TA 2", ta2ScopeText, ta2PupilText);
            var taAssignments = assignedTeam.Where(x => x.Role == TeamAssignmentRole.TeachingAssistant).ToList();
            if (taAssignments.Select(x => x.Member.Id).Distinct().Count() != taAssignments.Count)
                rowErrors.Add($"Row {rowNumber}: The same teaching assistant is assigned more than once.");
            foreach (var raw in new[] { (ta1Text, ta1ScopeText, ta1PupilText, "TA 1"), (ta2Text, ta2ScopeText, ta2PupilText, "TA 2") })
            {
                if (raw.Item1.Length == 0 && (raw.Item2.Length > 0 || raw.Item3.Length > 0))
                    rowErrors.Add($"Row {rowNumber}: {raw.Item4} support details require an assigned TA.");
            }
            foreach (var assignment in taAssignments.Where(x => x.Scope is SupportScope.PupilSpecificOneToOne or SupportScope.PupilSpecificTwoToOne))
            {
                if (assignment.SupportedPupilId is null ||
                    participantList.All(x => x.Id != assignment.SupportedPupilId.Value))
                    rowErrors.Add($"Row {rowNumber}: Pupil-specific TA support must target a pupil in the session.");
                var requiredCount = assignment.Scope == SupportScope.PupilSpecificOneToOne ? 1 : 2;
                if (taAssignments.Count(x => x.Scope == assignment.Scope &&
                                             x.SupportedPupilId == assignment.SupportedPupilId) != requiredCount)
                    rowErrors.Add($"Row {rowNumber}: {assignment.Scope} needs exactly {requiredCount} TA assignment(s) for the same pupil.");
            }
            foreach (var assignment in taAssignments.Where(x => x.Scope is SupportScope.ClassWide or SupportScope.SharedGroup))
            {
                if (assignment.SupportedPupilId is not null)
                    rowErrors.Add($"Row {rowNumber}: A pupil target is only valid for pupil-specific TA support.");
            }
            if (!string.Equals(lessonText, "PPA", StringComparison.OrdinalIgnoreCase) && participantList.Count == 0)
                rowErrors.Add($"Row {rowNumber}: Add at least one pupil, or set Lesson to PPA.");
            if (string.Equals(lessonText, "PPA", StringComparison.OrdinalIgnoreCase) && participantList.Count > 0)
                rowErrors.Add($"Row {rowNumber}: A PPA reservation cannot have pupil participants.");
            if (string.Equals(lessonText, "PPA", StringComparison.OrdinalIgnoreCase) &&
                assignedTeam.All(x => x.Role != TeamAssignmentRole.Teacher))
                rowErrors.Add($"Row {rowNumber}: Assign the teacher whose time is reserved for PPA.");
            if (rowErrors.Count == 0 && subject is not null)
            {
                var session = new TimetableSession
                {
                    Id = -rowNumber,
                    TimetableVersionId = versionId,
                    Day = day,
                    Start = start,
                    End = end,
                    SubjectId = subject.Id,
                    Subject = subject,
                    Task = taskText,
                    RoomId = room?.Id,
                    Room = room,
                    IsPpaReservation = string.Equals(subject.Name, "PPA", StringComparison.OrdinalIgnoreCase),
                    TeamAssignments = assignedTeam.Select(x => new SessionTeamAssignment
                    {
                        TeamMemberId = x.Member.Id,
                        TeamMember = x.Member,
                        Role = x.Role,
                        SupportScope = x.Scope,
                        SupportedPupilId = x.SupportedPupilId
                    }).ToList(),
                    Participants = participantList.Select(x => new SessionPupil { PupilId = x.Id, Pupil = x }).ToList()
                };
                mappedSessions.Add(session);
            }

            displayRows.Add(new ImportPreviewRowViewModel
            {
                RowNumber = rowNumber,
                Day = dayText,
                Start = startText,
                End = endText,
                Lesson = lessonText,
                Task = taskText,
                Room = roomText,
                Team = string.Join(", ", new[]
                {
                    teacherText,
                    ta1Text.Length == 0 ? "" : $"{ta1Text} [{ta1ScopeText} {ta1PupilText}]",
                    ta2Text.Length == 0 ? "" : $"{ta2Text} [{ta2ScopeText} {ta2PupilText}]"
                }.Where(x => x.Length > 0)),
                Pupils = pupilText,
                Errors = rowErrors
            });

            void AddTeam(string name, TeamMemberType expectedType, TeamAssignmentRole role, string label, string scopeText, string supportedPupilText)
            {
                if (name.Length == 0)
                    return;
                if (!teamMembers.TryGetValue(name, out var member))
                {
                    rowErrors.Add($"Row {rowNumber}: Unknown {label.ToLowerInvariant()} '{name}'.");
                    return;
                }
                if (member.IsCoverPool)
                {
                    rowErrors.Add($"Row {rowNumber}: '{name}' is in the Team Cover pool and cannot be assigned to the planned timetable.");
                    return;
                }
                if (member.Type != expectedType)
                {
                    rowErrors.Add($"Row {rowNumber}: '{name}' is not a {expectedType}.");
                    return;
                }
                SupportScope? supportScope = null;
                int? supportedPupilId = null;
                if (role == TeamAssignmentRole.TeachingAssistant)
                {
                    supportScope = string.IsNullOrWhiteSpace(scopeText)
                        ? SupportScope.SharedGroup
                        : Enum.TryParse<SupportScope>(scopeText, true, out var parsedScope)
                            ? parsedScope
                            : null;
                    if (supportScope is null)
                        rowErrors.Add($"Row {rowNumber}: Unknown {label} support scope '{scopeText}'.");
                    if (supportedPupilText.Length > 0)
                    {
                        if (pupils.TryGetValue(supportedPupilText, out var target))
                            supportedPupilId = target.Id;
                        else
                            rowErrors.Add($"Row {rowNumber}: Unknown supported pupil '{supportedPupilText}'.");
                    }
                }
                assignedTeam.Add((member, role, supportScope, supportedPupilId));
            }
        }

        if (displayRows.Count == 0)
            result.Errors = ["The Sessions worksheet contains no timetable rows."];
        var existingConflicts = await conflictDetection.FindAsync(
            schoolId, versionId, cancellationToken, mappedSessions);
        foreach (var finding in existingConflicts)
        {
            if (finding.FirstSessionId < 0 || finding.SecondSessionId < 0)
            {
                var importedSessionId = finding.FirstSessionId < 0
                    ? finding.FirstSessionId
                    : finding.SecondSessionId ?? 0;
                var rowNumber = Math.Abs(importedSessionId);
                var related = displayRows.FirstOrDefault(x => x.RowNumber == rowNumber);
                if (related is not null)
                    related.Errors.Add($"Conflict: {finding.Message}");
                else
                    result.Errors = result.Errors.Append($"Conflict: {finding.Message}").ToArray();
            }
        }

        result.Rows = displayRows;
        var token = Guid.NewGuid().ToString("N");
        cache.Set(CacheKey(userId, token),
            new CachedImport(schoolId, versionId, mappedSessions, displayRows),
            PreviewLifetime);
        result.Token = token;
        return result;

    }

    public async Task<int> CommitAsync(
        string token,
        int schoolId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        if (!cache.TryGetValue(CacheKey(userId, token), out CachedImport? preview) ||
            preview is null || preview.SchoolId != schoolId)
            throw new InvalidOperationException("Import preview expired or is not available to this user. Upload and preview again.");
        if (preview.Rows.Any(x => x.Errors.Count > 0))
            throw new InvalidOperationException("Resolve all validation and conflict findings before importing.");

        var version = await db.TimetableVersions.SingleOrDefaultAsync(
            x => x.Id == preview.VersionId && x.SchoolId == schoolId, cancellationToken);
        if (version is null || version.State != VersionState.Draft)
            throw new InvalidOperationException("The selected timetable is no longer a draft.");

        var freshConflicts = await conflictDetection.FindAsync(
            schoolId, version.Id, cancellationToken, preview.Sessions);
        if (freshConflicts.Any(x => x.FirstSessionId < 0 || x.SecondSessionId < 0))
            throw new InvalidOperationException("The draft changed after preview; a new conflict was found. Preview the import again.");

        foreach (var session in preview.Sessions)
        {
            session.Id = 0;
            session.TimetableVersion = version;
            session.Subject = null!;
            session.Room = null;
            foreach (var participant in session.Participants)
            {
                participant.Session = session;
                participant.Pupil = null!;
            }
            foreach (var assignment in session.TeamAssignments)
            {
                assignment.Session = session;
                assignment.TeamMember = null!;
                assignment.SupportedPupil = null;
            }
            db.TimetableSessions.Add(session);
        }
        await db.SaveChangesAsync(cancellationToken);
        cache.Remove(CacheKey(userId, token));
        return preview.Sessions.Count;
    }

    public static XLWorkbook CreateTemplate()
    {
        var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Sessions");
        var headers = RequiredHeaders;
        for (var column = 0; column < headers.Length; column++)
        {
            var cell = sheet.Cell(1, column + 1);
            cell.Value = headers[column];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.DarkBlue;
            cell.Style.Font.FontColor = XLColor.White;
        }
        sheet.Cell(2, 1).Value = "Monday";
        sheet.Cell(2, 2).Value = "10:00";
        sheet.Cell(2, 3).Value = "10:45";
        sheet.Cell(2, 4).Value = "Science";
        sheet.Cell(2, 5).Value = "Observe and record results";
        sheet.Cell(2, 6).Value = "Science Room";
        sheet.Cell(2, 7).Value = "Robin Teacher";
        sheet.Cell(2, 8).Value = "Casey TA";
        sheet.Cell(2, 9).Value = "";
        sheet.Cell(2, 10).Value = "SharedGroup";
        sheet.Cell(2, 11).Value = "";
        sheet.Cell(2, 12).Value = "";
        sheet.Cell(2, 13).Value = "";
        sheet.Cell(2, 14).Value = "Learner A; Learner B";
        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents();
        return workbook;
    }

    public static byte[] Export(TimetableVersion version)
    {
        var workbook = CreateTemplate();
        var sheet = workbook.Worksheet("Sessions");
        sheet.Row(2).Clear(XLClearOptions.Contents);
        var row = 2;
        foreach (var session in version.Sessions.OrderBy(x => x.Day).ThenBy(x => x.Start))
        {
            sheet.Cell(row, 1).Value = session.Day.ToString();
            sheet.Cell(row, 2).Value = session.Start.ToString("HH:mm", CultureInfo.InvariantCulture);
            sheet.Cell(row, 3).Value = session.End.ToString("HH:mm", CultureInfo.InvariantCulture);
            sheet.Cell(row, 4).Value = session.Subject.Name;
            sheet.Cell(row, 5).Value = session.Task;
            sheet.Cell(row, 6).Value = session.Room?.Name ?? "";
            sheet.Cell(row, 7).Value = session.TeamAssignments
                .FirstOrDefault(x => x.Role == TeamAssignmentRole.Teacher)?.TeamMember.Name ?? "";
            var assistants = session.TeamAssignments
                .Where(x => x.Role == TeamAssignmentRole.TeachingAssistant)
                .Select(x => x.TeamMember.Name).Take(2).ToArray();
            sheet.Cell(row, 8).Value = assistants.ElementAtOrDefault(0) ?? "";
            sheet.Cell(row, 9).Value = assistants.ElementAtOrDefault(1) ?? "";
            var assistantAssignments = session.TeamAssignments
                .Where(x => x.Role == TeamAssignmentRole.TeachingAssistant).Take(2).ToArray();
            sheet.Cell(row, 10).Value = assistantAssignments.ElementAtOrDefault(0)?.SupportScope?.ToString() ?? "";
            sheet.Cell(row, 11).Value = assistantAssignments.ElementAtOrDefault(0)?.SupportedPupil?.DisplayName ?? "";
            sheet.Cell(row, 12).Value = assistantAssignments.ElementAtOrDefault(1)?.SupportScope?.ToString() ?? "";
            sheet.Cell(row, 13).Value = assistantAssignments.ElementAtOrDefault(1)?.SupportedPupil?.DisplayName ?? "";
            sheet.Cell(row, 14).Value = string.Join("; ",
                session.Participants.Select(x => x.Pupil.DisplayName).OrderBy(x => x));
            row++;
        }
        sheet.Range(2, 1, Math.Max(2, row - 1), RequiredHeaders.Length).CreateTable("SessionsTable");
        sheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static string Get(IXLRow row, IReadOnlyDictionary<string, int> columns, string name) =>
        row.Cell(columns[name]).GetFormattedString().Trim();

    private static bool TryParseTime(IXLCell cell, out TimeOnly time)
    {
        if (cell.TryGetValue<DateTime>(out var dateTime))
        {
            time = TimeOnly.FromDateTime(dateTime);
            return true;
        }
        var text = cell.GetFormattedString().Trim();
        return TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out time) ||
               TimeOnly.TryParse(text, CultureInfo.CurrentCulture, out time);
    }

    private static string CacheKey(string userId, string token) => $"timetable-import:{userId}:{token}";

    private sealed record CachedImport(
        int SchoolId,
        int VersionId,
        List<TimetableSession> Sessions,
        List<ImportPreviewRowViewModel> Rows);
}
