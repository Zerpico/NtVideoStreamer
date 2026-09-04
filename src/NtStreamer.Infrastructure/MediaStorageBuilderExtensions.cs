using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NtStreamer.Core.Configuration;
using NtStreamer.Infrastructure.Contracts;
using NtStreamer.Infrastructure.Persistence;
using LinqToDB;
using LinqToDB.Extensions.DependencyInjection;
using LinqToDB.DataProvider.SQLite;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NtStreamer.Infrastructure.Services;

namespace NtStreamer.Infrastructure;

public static class MediaStorageBuilderExtensions
{
    public static IHostApplicationBuilder UseMediaFileStorage(this IHostApplicationBuilder builder)
    {
        builder.Services.AddLinqToDBContext<MediaIndexDbContext>((service, options) =>
        {
            IOptions<StorageConfig> storageConfig = service.GetRequiredService<IOptions<StorageConfig>>();
            var rootPath = ResolveRootPath(storageConfig.Value);
            // var connectionString = $"Data Source={Path.Combine(rootPath, ".index.db")};Mode=ReadWriteCreate;Cache=Shared";
            var con = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder()
            {
                DataSource = Path.Combine(rootPath, ".index.db"),
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
                Cache = Microsoft.Data.Sqlite.SqliteCacheMode.Shared
            };

            return options
                .UseSQLite(con.ToString(), SQLiteProvider.Microsoft);
        });


        builder.Services.Configure<StorageConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Storage)));
        builder.Services.AddScoped<IFileStorageRepository, MediaFileStorageRepository>();
        return builder;
    }
    private static string ResolveRootPath(StorageConfig config)
    {
        string path = config?.RootPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path))
            path = AppContext.BaseDirectory;
        else if (!Path.IsPathRooted(path))
            path = Path.Combine(AppContext.BaseDirectory, path);
        return Path.GetFullPath(path);
    }
}
