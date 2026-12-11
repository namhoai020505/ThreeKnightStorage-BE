using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace ThreeKnightStorage.Infrastructure.Persistence;

public sealed class ThreeKnightStorageDbContextFactory : IDesignTimeDbContextFactory<ThreeKnightStorageDbContext>
{
    public ThreeKnightStorageDbContext CreateDbContext(string[] args)
    {
        var basePath = Directory.GetCurrentDirectory();
        var candidates = new[]
        {
            basePath,
            Path.GetFullPath(Path.Combine(basePath, "..", "ThreeKnightStorage")),
            Path.GetFullPath(Path.Combine(basePath, "ThreeKnightStorage")),
            Path.GetFullPath(Path.Combine(basePath, "BE", "ThreeKnightStorage"))
        };
        var configPath = candidates.FirstOrDefault(dir => File.Exists(Path.Combine(dir, "appsettings.json"))) ?? basePath;

        var configBuilder = new ConfigurationBuilder()
            .SetBasePath(configPath)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables();

        if (args is { Length: > 0 })
        {
            configBuilder.AddCommandLine(args);
        }

        var configuration = configBuilder.Build();

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=ThreeKnightStorage_Migrations;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

        var optionsBuilder = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>();
        optionsBuilder.UseSqlServer(connectionString, sql =>
        {
            sql.MigrationsAssembly(typeof(ThreeKnightStorageDbContext).Assembly.FullName);
            sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
        });

        return new ThreeKnightStorageDbContext(optionsBuilder.Options);
    }
}
