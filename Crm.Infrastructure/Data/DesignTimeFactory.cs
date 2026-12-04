using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Crm.Infrastructure.Data;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<CrmDbContext>
{
    public CrmDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<CrmDbContext>()
            .UseSqlServer("Server=localhost;Database=Crm;User Id=sa;Password=unused;TrustServerCertificate=True")
            .Options);
}