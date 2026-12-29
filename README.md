# Phoenix Timetable

An early .NET application prototype for replacing the Excel timetable as the live system. Excel is a reference and an explicit import/export format; it is not used as the application's runtime or database.

## Safety and current status

- The application creates a local SQLite database at `Timetable.Web/App_Data/timetable.db`.
- First run seeds fictional school, class, pupil, team, room, subject, and draft timetable data. It does not import the source Acorn workbook.
- The source `.xlsm` workbook and its real staff/pupil records are not included in this repository. The workbook was only inspected for structure; it remains unchanged and macros were not run.
- Excel upload currently supports `.xlsx` and `.xlsm` files up to 10 MB, with an authorization confirmation, validation/preview, and an explicit import into a draft. The importer expects the documented template below; it is not yet a direct migration of the Acorn workbook.
- This is an evaluation prototype, not a production deployment. Do not enter real learner or staff data until organizational approval and production security, privacy, retention, backup, and deployment controls are in place.

## Test and run locally

Requires the .NET 10 SDK. In PowerShell, from the repository root:

```powershell
$env:PATH="$env:USERPROFILE\.dotnet;"+$env:PATH
dotnet restore .\TimetableApp.slnx
dotnet test .\TimetableApp.slnx
dotnet run --project .\Timetable.Web\Timetable.Web.csproj --urls http://localhost:5080
```

Open `http://localhost:5080/Account/Setup` on first run and create the initial administrator; no shared demo password is seeded. Keep the PowerShell window running while using the app. Stop it with `Ctrl+C`.

To try the main workflows:

1. Open **Whole School** and inspect the fictional weekly draft. It includes separate lesson/subject, task, room, teacher, TA, and pupil participation fields.
2. Try editing a draft session. Review the conflict panel; the seed includes an intentional Wednesday part-time availability conflict, so publishing is blocked until conflicts are resolved.
3. Open **Today** and try a temporary staff or pupil absence and cover assignment. These entries are overlays and do not edit the planned weekly timetable.
4. Open **Excel import**, download the template, then upload it with the authorization confirmation. Review validation and preview before choosing to import into a draft.
5. Review the published/draft workflow, school setup, user roles, and audit history. Menu items are role-restricted.

The automated test suite is:

```powershell
dotnet test .\TimetableApp.slnx
```

## Workbook-to-application direction

The source workbook inventory shows a whole-school timetable alongside lookup/reference material and individual views, with extensive formatting and validation. The app should preserve the meaningful behaviour rather than reproduce workbook cell layouts.

| Timetable need | Prototype direction | Current boundary |
|---|---|---|
| Whole-school weekly plan | Timetable versions and sessions shown in a weekly view | The view still needs to be shaped with Jim against the real working screen |
| Pupil's home class versus lesson location | Pupil-to-class relationship is separate from the session room | Do not treat a room as a pupil's home class |
| Subjects, tasks, and rooms | Separate subject and room records; task is session-specific | Subject/room colours and editing need further user-led refinement |
| Teacher and TA assignment | Team assignments support teachers and up to two TAs, with class/group/pupil support scopes | Validate the exact assignment rules and display against the source workflow |
| PPA, Team Cover, and part-time availability | PPA reservations, cover-pool team members, and availability rules are represented | Full equivalence to every workbook case has not yet been confirmed |
| Today's absence and temporary cover | Separate daily overrides layered over the planned version | Does not modify the published weekly plan |
| Individual staff/pupil timetables | The same planned sessions can be queried by participant | Dedicated, easy-to-read views remain to be designed |
| Timing/session structure changes | Sessions store start/end times | No versioned day/session editor or cascading time-change workflow yet |
| Conflict highlighting | Checks for overlapping pupils, team members, rooms, and unavailability | Review display and rules with users before treating as complete |

Use fictional data while refining this mapping. No real records have been migrated. Direct compatibility with the Acorn workbook and its formatting/macros is not claimed.

## Roles and future sign-in

The prototype has Administrator, Scheduler, and Viewer roles. An initial administrator is created through setup; administrators can add users and assign app roles. Microsoft 365 / Entra ID sign-in and security-group-to-role mapping are not configured. A future design can combine group-based access with an administrator's ability to add or manage app users, subject to identity and IT review.

## Excel template

Use the `Sessions` worksheet with these columns in row 1:

`Day`, `Start`, `End`, `Lesson`, `Task`, `Room`, `Teacher`, `TA 1`, `TA 2`, `TA 1 Scope`, `TA 1 Pupil`, `TA 2 Scope`, `TA 2 Pupil`, `Pupils`

Days must be weekdays. Pupil names in a shared session are separated by semicolons. TA scope values are `ClassWide`, `SharedGroup`, `PupilSpecificOneToOne`, or `PupilSpecificTwoToOne`; pupil-specific scopes require the supported pupil name. Names must match active records in the school's setup. Import does not create reference records implicitly.

## Solution structure

- `Timetable.Web` — ASP.NET Core MVC application, SQLite/EF Core data model, authentication, workflows, and Excel pipeline.
- `Timetable.Tests` — focused tests for conflict detection and Excel handling.
- `TimetableApp.slnx` — solution file.
