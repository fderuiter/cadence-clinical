using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore.Diagnostics;

using Npgsql;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Binds PostgreSQL session setting <c>cadence.blinding_scope = 'allocate'</c> whenever an
/// <see cref="AllocateDbContext"/> Npgsql connection opens and clears it before returning the connection
/// to the pool, satisfying <c>PLAT-UNIQUE-002</c> <c>RESTRICTIVE</c> RLS without leaking scope across schemas.
/// </summary>
public sealed class AllocateBlindingScopeConnectionInterceptor : DbConnectionInterceptor
{
    public static readonly AllocateBlindingScopeConnectionInterceptor Instance = new();

    private const string SetScopeSql =
        $"SELECT pg_catalog.set_config('{AllocateBlindingIsolationSql.BlindingScopeSetting}', @scope, false)";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        if (connection is NpgsqlConnection npgsql)
        {
            ExecuteSetScope(npgsql, AllocateBlindingIsolationSql.BlindingScopeValue);
        }

        base.ConnectionOpened(connection, eventData);
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (connection is NpgsqlConnection npgsql)
        {
            await ExecuteSetScopeAsync(npgsql, AllocateBlindingIsolationSql.BlindingScopeValue, cancellationToken)
                .ConfigureAwait(false);
        }

        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken).ConfigureAwait(false);
    }

    public override InterceptionResult ConnectionClosing(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        if (connection is NpgsqlConnection npgsql && npgsql.State == ConnectionState.Open)
        {
            ExecuteSetScope(npgsql, string.Empty);
        }

        return base.ConnectionClosing(connection, eventData, result);
    }

    public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        if (connection is NpgsqlConnection npgsql && npgsql.State == ConnectionState.Open)
        {
            await ExecuteSetScopeAsync(npgsql, string.Empty, CancellationToken.None).ConfigureAwait(false);
        }

        return await base.ConnectionClosingAsync(connection, eventData, result).ConfigureAwait(false);
    }

    private static void ExecuteSetScope(NpgsqlConnection connection, string scopeValue)
    {
        using var cmd = new NpgsqlCommand(SetScopeSql, connection);
        cmd.Parameters.AddWithValue("scope", scopeValue);
        cmd.ExecuteNonQuery();
    }

    private static async Task ExecuteSetScopeAsync(
        NpgsqlConnection connection,
        string scopeValue,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(SetScopeSql, connection);
        cmd.Parameters.AddWithValue("scope", scopeValue);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
