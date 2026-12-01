using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;
using FluxPayAPI.TestSupport;

[assembly: AssemblyFixture(typeof(PostgreSqlFixture))]

namespace FluxPayAPI.TestSupport;

public sealed class PostgreSqlFixture : IAsyncDisposable
{
    private readonly Lazy<Task<PostgreSqlContainer>> _postgres = new(StartAsync);

    internal async Task<string> GetIsolatedConnectionStringAsync()
    {
        var postgres = await _postgres.Value;
        return new NpgsqlConnectionStringBuilder(postgres.GetConnectionString())
        {
            Database = $"test_{Guid.NewGuid():N}"
        }.ConnectionString;
    }

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        var postgres = new PostgreSqlBuilder("postgres:18.7-alpine").Build();
        try
        {
            await postgres.StartAsync();
            return postgres;
        }
        catch
        {
            await postgres.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_postgres.IsValueCreated && _postgres.Value.IsCompletedSuccessfully)
            await _postgres.Value.Result.DisposeAsync();
    }
}
