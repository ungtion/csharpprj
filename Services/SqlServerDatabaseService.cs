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
        await EnsureConnectivityChecksTableAsync(connection);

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

    public async Task<DatabaseConnectivityResult> WriteAndReadConnectivityCheckAsync(string testText)
    {
        testText = testText?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(testText))
        {
            return new DatabaseConnectivityResult(0, string.Empty, DateTime.MinValue, false);
        }

        if (testText.Length > 500)
        {
            return new DatabaseConnectivityResult(0, string.Empty, DateTime.MinValue, false);
        }

        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await EnsureConnectivityChecksTableAsync(connection);

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();

        await using var insertCommand = connection.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = """
            INSERT INTO dbo.DatabaseConnectivityChecks (TestText)
            VALUES (@TestText);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """;
        insertCommand.Parameters.Add("@TestText", System.Data.SqlDbType.NVarChar, 500).Value = testText;

        var id = (int)(await insertCommand.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("数据库未返回测试记录编号。"));

        await using var readCommand = connection.CreateCommand();
        readCommand.Transaction = transaction;
        readCommand.CommandText = """
            SELECT TestText, CreatedAt
            FROM dbo.DatabaseConnectivityChecks
            WHERE Id = @Id;
            """;
        readCommand.Parameters.Add("@Id", System.Data.SqlDbType.Int).Value = id;

        await using var reader = await readCommand.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            throw new InvalidOperationException("写入后未能从数据库读回测试记录。");
        }

        var savedText = reader.GetString(0);
        var createdAt = reader.GetDateTime(1);
        await transaction.CommitAsync();

        return new DatabaseConnectivityResult(id, savedText, createdAt, savedText == testText);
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

    private static async Task EnsureConnectivityChecksTableAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF OBJECT_ID(N'dbo.DatabaseConnectivityChecks', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.DatabaseConnectivityChecks
                (
                    Id int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    CreatedAt datetime2 NOT NULL CONSTRAINT DF_DatabaseConnectivityChecks_CreatedAt DEFAULT SYSDATETIME(),
                    TestText nvarchar(500) NOT NULL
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

internal sealed record DatabaseConnectivityResult(
    int Id,
    string SavedText,
    DateTime CreatedAt,
    bool TextMatches);
