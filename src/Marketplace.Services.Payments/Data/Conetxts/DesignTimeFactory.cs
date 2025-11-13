using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Marketplace.Services.Payments.Data.Conetxts;

public class DesignTimeFactory : IDesignTimeDbContextFactory<PaymentsDbContext>
{
    public PaymentsDbContext CreateDbContext(string[] args)
    {
        var opts = new DbContextOptionsBuilder<PaymentsDbContext>()
.UseNpgsql("Host=localhost;Port=5432;Database=payments;Username=app;Password=app")
            .Options;
        return new PaymentsDbContext(opts);
    }
}