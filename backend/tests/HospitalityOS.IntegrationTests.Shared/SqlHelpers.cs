using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>Small raw SQL helpers for tests that check the database layer directly.</summary>
public static class SqlHelpers
{
    public static async Task<T> ScalarAsync<T>(string connectionString, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return await connection.ScalarAsync<T>(sql, null, cancellationToken, parameters);
    }

    public static async Task<T> ScalarAsync<T>(
        this NpgsqlConnection connection,
        string sql,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(connection);
#pragma warning disable CA2100 // Test SQL is constant; values are parameters.
        await using var command = new NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.BindRunClock();
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is null or DBNull ? default! : (T)result;
    }

    public static async Task ExecuteAsync(this NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
#pragma warning disable CA2100 // Test SQL is constant.
        await using var command = new NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
