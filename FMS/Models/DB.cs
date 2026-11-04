using Microsoft.EntityFrameworkCore;

namespace FMS.Models;
public class DB(DbContextOptions options) : DbContext(options)
{
    public DbSet<User> Users { get; set; }

}

public class User
{
}