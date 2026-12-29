using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Timetable.Web.Data;

public sealed class TimetableDbContextFactory : IDesignTimeDbContextFactory<TimetableDbContext>
{
    public TimetableDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TimetableDbContext>()
            .UseSqlite("Data Source=App_Data/timetable.db")
            .Options;
        return new TimetableDbContext(options);
    }
}
