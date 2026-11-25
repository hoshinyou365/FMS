using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FMS.Models;

// Keep migration generation independent of web-host startup, background jobs, and runtime logging.
public sealed class DBDesignTimeFactory : IDesignTimeDbContextFactory<DB>
{
    public DB CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<DB>()
        .UseSqlServer("Server=(LocalDB)\\MSSQLLocalDB;Database=FMS_DB;Trusted_Connection=True;TrustServerCertificate=True")
        .Options);
}
