using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Timetable.Web.Data;
using Timetable.Web.Models;
using Timetable.Web.Services;

namespace Timetable.Tests;

public sealed class ConflictDetectionServiceTests
{
    [Fact]
    public async Task Shared_pupils_in_one_session_do_not_create_false_conflicts()
    {
        await using var fixture = await Fixture.CreateAsync();
        var firstPupil = fixture.Pupils[0];
        var secondPupil = fixture.Pupils[1];
        fixture.Version.Sessions.Add(Session(
            fixture, DayOfWeek.Monday, 10, 0, 10, 45, fixture.Subjects[0], fixture.Rooms[0],
            fixture.TeamMembers[0], firstPupil, secondPupil));
        fixture.Version.Sessions.Add(Session(
            fixture, DayOfWeek.Monday, 10, 0, 10, 45, fixture.Subjects[1], fixture.Rooms[1],
            fixture.TeamMembers[1], fixture.Pupils[2]));
        await fixture.Db.SaveChangesAsync();

        var findings = await new ConflictDetectionService(fixture.Db)
            .FindAsync(fixture.School.Id, fixture.Version.Id);

        Assert.Empty(findings);
    }

    [Fact]
    public async Task Overlapping_pupil_team_and_room_assignments_are_all_reported()
    {
        await using var fixture = await Fixture.CreateAsync();
        var pupil = fixture.Pupils[0];
        fixture.Version.Sessions.Add(Session(
            fixture, DayOfWeek.Monday, 10, 0, 10, 45, fixture.Subjects[0], fixture.Rooms[0],
            fixture.TeamMembers[0], pupil));
        fixture.Version.Sessions.Add(Session(
            fixture, DayOfWeek.Monday, 10, 30, 11, 0, fixture.Subjects[1], fixture.Rooms[0],
            fixture.TeamMembers[0], pupil));
        await fixture.Db.SaveChangesAsync();

        var findings = await new ConflictDetectionService(fixture.Db)
            .FindAsync(fixture.School.Id, fixture.Version.Id);

        Assert.Contains(findings, x => x.Kind == "Pupil");
        Assert.Contains(findings, x => x.Kind == "Team member");
        Assert.Contains(findings, x => x.Kind == "Room");
    }

    [Fact]
    public async Task Part_time_unavailability_blocks_publishing()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Db.TeamMemberAvailabilities.Add(new TeamMemberAvailability
        {
            TeamMemberId = fixture.TeamMembers[0].Id,
            Day = DayOfWeek.Wednesday,
            Start = new TimeOnly(13, 0),
            End = new TimeOnly(15, 0),
            Kind = AvailabilityKind.PartTimeUnavailable,
            Note = "Part-time hours"
        });
        fixture.Version.Sessions.Add(Session(
            fixture, DayOfWeek.Wednesday, 13, 15, 14, 0, fixture.Subjects[0], fixture.Rooms[0],
            fixture.TeamMembers[0], fixture.Pupils[0]));
        await fixture.Db.SaveChangesAsync();

        var workflow = new TimetableWorkflowService(
            fixture.Db,
            new ConflictDetectionService(fixture.Db),
            new AuditService(fixture.Db));
        var findings = await workflow.PublishAsync(fixture.School.Id, fixture.Version.Id, "scheduler@example.test");

        Assert.Contains(findings, x => x.Kind == "Availability");
        Assert.Equal(VersionState.Draft, fixture.Version.State);
    }

    [Fact]
    public async Task Empty_timetable_cannot_be_published()
    {
        await using var fixture = await Fixture.CreateAsync();
        var workflow = new TimetableWorkflowService(
            fixture.Db,
            new ConflictDetectionService(fixture.Db),
            new AuditService(fixture.Db));

        var findings = await workflow.PublishAsync(fixture.School.Id, fixture.Version.Id, "scheduler@example.test");

        Assert.Contains(findings, x => x.Kind == "Empty timetable");
        Assert.Equal(VersionState.Draft, fixture.Version.State);
    }

    [Fact]
    public async Task Excel_preview_requires_valid_references_and_commit_adds_only_after_confirmation()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new ExcelTimetableService(
            fixture.Db,
            new ConflictDetectionService(fixture.Db),
            cache);
        using var workbook = ExcelTimetableService.CreateTemplate();
        var sample = workbook.Worksheet("Sessions");
        sample.Cell(2, 4).Value = "Science";
        sample.Cell(2, 5).Value = "Test imported session";
        sample.Cell(2, 6).Value = "Room One";
        sample.Cell(2, 7).Value = "Teacher One";
        sample.Cell(2, 8).Value = "TA One";
        sample.Cell(2, 9).Value = "";
        sample.Cell(2, 10).Value = "PupilSpecificOneToOne";
        sample.Cell(2, 11).Value = "Learner 1";
        sample.Cell(2, 12).Value = "";
        sample.Cell(2, 13).Value = "";
        sample.Cell(2, 14).Value = "Learner 1";
        using var source = new MemoryStream();
        workbook.SaveAs(source);
        source.Position = 0;

        var preview = await service.PreviewAsync(
            source, fixture.School.Id, fixture.Version.Id, "test-user");

        Assert.Single(preview.Rows);
        Assert.Empty(preview.Rows[0].Errors);
        Assert.NotNull(preview.Token);
        Assert.Empty(fixture.Version.Sessions);

        var imported = await service.CommitAsync(
            preview.Token!, fixture.School.Id, "test-user");

        Assert.Equal(1, imported);
        Assert.Equal(1, await fixture.Db.TimetableSessions.CountAsync());
        var assignment = await fixture.Db.SessionTeamAssignments
            .SingleAsync(x => x.Role == TeamAssignmentRole.TeachingAssistant);
        Assert.Equal(SupportScope.PupilSpecificOneToOne, assignment.SupportScope);
        Assert.Equal(fixture.Pupils[0].Id, assignment.SupportedPupilId);
    }

    private static TimetableSession Session(
        Fixture fixture,
        DayOfWeek day,
        int startHour,
        int startMinute,
        int endHour,
        int endMinute,
        Subject subject,
        Room room,
        TeamMember teacher,
        params Pupil[] pupils)
    {
        var session = new TimetableSession
        {
            TimetableVersion = fixture.Version,
            Day = day,
            Start = new TimeOnly(startHour, startMinute),
            End = new TimeOnly(endHour, endMinute),
            Subject = subject,
            Task = "Test activity",
            Room = room
        };
        session.TeamAssignments.Add(new SessionTeamAssignment
        {
            TeamMember = teacher,
            Role = TeamAssignmentRole.Teacher
        });
        foreach (var pupil in pupils)
            session.Participants.Add(new SessionPupil { Pupil = pupil });
        return session;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly Microsoft.Data.Sqlite.SqliteConnection connection;
        public TimetableDbContext Db { get; }
        public School School { get; }
        public TimetableVersion Version { get; }
        public TeamMember[] TeamMembers { get; }
        public Pupil[] Pupils { get; }
        public Room[] Rooms { get; }
        public Subject[] Subjects { get; }

        private Fixture(
            Microsoft.Data.Sqlite.SqliteConnection connection,
            TimetableDbContext db,
            School school,
            TimetableVersion version,
            TeamMember[] teamMembers,
            Pupil[] pupils,
            Room[] rooms,
            Subject[] subjects)
        {
            this.connection = connection;
            Db = db;
            School = school;
            Version = version;
            TeamMembers = teamMembers;
            Pupils = pupils;
            Rooms = rooms;
            Subjects = subjects;
        }

        public static async Task<Fixture> CreateAsync()
        {
            var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<TimetableDbContext>().UseSqlite(connection).Options;
            var db = new TimetableDbContext(options);
            await db.Database.EnsureCreatedAsync();
            var school = new School { Name = "Fictional test school" };
            db.Schools.Add(school);
            await db.SaveChangesAsync();
            var team = new[]
            {
                new TeamMember { SchoolId = school.Id, Name = "Teacher One", Type = TeamMemberType.Teacher },
                new TeamMember { SchoolId = school.Id, Name = "Teacher Two", Type = TeamMemberType.Teacher },
                new TeamMember { SchoolId = school.Id, Name = "TA One", Type = TeamMemberType.TeachingAssistant }
            };
            var homeClass = new SchoolClass { SchoolId = school.Id, Name = "Test class" };
            db.TeamMembers.AddRange(team);
            db.Classes.Add(homeClass);
            await db.SaveChangesAsync();
            var pupils = Enumerable.Range(1, 3).Select(i => new Pupil
            {
                SchoolId = school.Id,
                FirstName = "Learner",
                LastName = i.ToString(),
                HomeClassId = homeClass.Id
            }).ToArray();
            var rooms = new[]
            {
                new Room { SchoolId = school.Id, Name = "Room One" },
                new Room { SchoolId = school.Id, Name = "Room Two" }
            };
            var subjects = new[]
            {
                new Subject { SchoolId = school.Id, Name = "Science" },
                new Subject { SchoolId = school.Id, Name = "Maths" }
            };
            var version = new TimetableVersion { SchoolId = school.Id, Name = "Draft" };
            db.Pupils.AddRange(pupils);
            db.Rooms.AddRange(rooms);
            db.Subjects.AddRange(subjects);
            db.TimetableVersions.Add(version);
            await db.SaveChangesAsync();
            return new Fixture(connection, db, school, version, team, pupils, rooms, subjects);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
