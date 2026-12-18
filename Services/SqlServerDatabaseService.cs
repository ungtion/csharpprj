using Microsoft.Data.SqlClient;

namespace CSharpProject;

internal sealed class SqlServerDatabaseService
{
    private const string ConnectionString =
        "Server=(local)\\SQLEXPRESS;Database=TestDB;Integrated Security=True;Encrypt=True;TrustServerCertificate=True";

    public async Task<(bool IsConnected, string ServerName, string DatabaseName, string LoginName)> TestConnectionAsync()
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await EnsureRecordsTableAsync(connection);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT @@SERVERNAME, DB_NAME(), SUSER_SNAME();";

        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();

        return (
            true,
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2));
    }

    public async Task<int> InsertAdcRecordAsync(string serialNumber, int adcValue, string description)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await EnsureRecordsTableAsync(connection);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO dbo.AdcRecords (RecordedAt, SerialNumber, AdcValue, Description)
            VALUES (@RecordedAt, @SerialNumber, @AdcValue, @Description);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """;
        command.Parameters.AddWithValue("@RecordedAt", DateTime.Now);
        command.Parameters.AddWithValue("@SerialNumber", serialNumber);
        command.Parameters.AddWithValue("@AdcValue", adcValue);
        command.Parameters.AddWithValue("@Description", description);

        return (int)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("数据库未返回新记录编号。"));
    }

    public async Task<IReadOnlyList<AdcDatabaseRecord>> ReadRecentAdcRecordsAsync(int count = 100)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await EnsureRecordsTableAsync(connection);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TOP (@Count) Id, RecordedAt, SerialNumber, AdcValue, Description
            FROM dbo.AdcRecords
            ORDER BY Id DESC;
            """;
        command.Parameters.AddWithValue("@Count", count);

        var records = new List<AdcDatabaseRecord>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            records.Add(new AdcDatabaseRecord(
                reader.GetInt32(0),
                reader.GetDateTime(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetString(4)));
        }

        return records;
    }

    private static async Task EnsureRecordsTableAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF OBJECT_ID(N'dbo.AdcRecords', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.AdcRecords
                (
                    Id int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    RecordedAt datetime2 NOT NULL,
                    SerialNumber nvarchar(100) NOT NULL,
                    AdcValue int NOT NULL,
                    Description nvarchar(50) NOT NULL
                );
            END;
            """;
        await command.ExecuteNonQueryAsync();
    }
}

internal sealed record AdcDatabaseRecord(
    int Id,
    DateTime RecordedAt,
    string SerialNumber,
    int AdcValue,
    string Description);
