using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// Test SQL never reads the database's <c>now()</c> or <c>current_date</c>: the API under test runs on the run's
/// <see cref="TestClock"/>, not on the machine's date. Test SQL writes <c>@now</c> instead, and every helper that runs SQL
/// binds it here to <see cref="TestClock.Now"/> (a date is passed explicitly, in the hotel's time zone).
/// </summary>
public static class RunClockSql
{
    public const string NowParameter = "now";

    /// <summary>Binds <c>@now</c> to the run's clock when the command uses it and the caller did not bind it.</summary>
    public static NpgsqlCommand BindRunClock(this NpgsqlCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.CommandText.Contains("@" + NowParameter, StringComparison.Ordinal) && !command.Parameters.Contains(NowParameter))
        {
            command.Parameters.AddWithValue(NowParameter, TestClock.Now);
        }

        return command;
    }
}
