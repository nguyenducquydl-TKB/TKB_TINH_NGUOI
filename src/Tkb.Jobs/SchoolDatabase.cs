using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Tkb.Security;

namespace Tkb.Web.Security;

public static class SchoolDatabase
{
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder builder, IConfiguration config)
    {
        var provider = config["Storage:Provider"] ?? "PostgreSQL";
        var connection = config.GetConnectionString("Security")
            ?? throw new InvalidOperationException("Thiếu cấu hình cơ sở dữ liệu.");
        if (provider == "PostgreSQL") return builder.UseNpgsql(connection);
        if (provider != "SQLite") throw new InvalidOperationException("Loại cơ sở dữ liệu không được hỗ trợ.");

        var sqlite = new SqliteConnectionStringBuilder(connection);
        if (!Path.IsPathFullyQualified(sqlite.DataSource))
            throw new InvalidOperationException("Tệp dữ liệu PC phải có đường dẫn tuyệt đối.");
        sqlite.ForeignKeys = true;
        sqlite.DefaultTimeout = 30;
        return builder.UseSqlite(sqlite.ToString());
    }

    public static SecurityDb Open(IConfiguration config)
    {
        var builder = new DbContextOptionsBuilder<SecurityDb>();
        Configure(builder, config);
        return new SecurityDb(builder.Options);
    }
}
