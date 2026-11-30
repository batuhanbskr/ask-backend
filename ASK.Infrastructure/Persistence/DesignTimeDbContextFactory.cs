using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ASK.Infrastructure.Persistence;

/// <summary>
/// EF Core migration araçları için tasarım zamanı fabrikası.
/// Gerçek bağlantıya ihtiyaç duymadan migration oluşturmayı sağlar.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();

        // Migration oluşturma sırasında geçici bağlantı dizesi kullanılır.
        // Gerçek bağlantı appsettings.json'dan okunur.
        optionsBuilder.UseMySql(
            "Server=localhost;Port=3306;Database=askteknikhir_b2bdb;User=askteknikhir_admin;Password=ASK_b2badmin2026.;CharSet=utf8mb4;",
            new MySqlServerVersion(new Version(8, 0, 35)),
            x => x.MigrationsAssembly("ASK.Infrastructure"));

        return new AppDbContext(optionsBuilder.Options);
    }
}
