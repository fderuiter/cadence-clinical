using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

using Npgsql;

namespace Cadence.Kernel.Persistence.Tenancy;

/// <summary>
/// The one place the database tenant is set (K-ID-2, ADR-2250 rule 2, ADR-2668). Every connection a
/// <see cref="KernelDbContext"/> opens gets <see cref="TenantIsolationSql.TenantSetting"/> set to the context's
/// tenant before any statement runs, holds one scoped connection lease across the context's reads and writes, and
/// clears the setting before the connection goes back to the pool. A context with no tenant cannot open a connection
/// at all, so a request without a tenant fails instead of reading nothing.
/// </summary>
/// <remarks>
/// The setting lasts for the connection lease rather than one transaction, because a command or export reads multiple
/// tables as separate statements. Each lease belongs to one context and so to one tenant. Npgsql also discards session
/// state when a connection returns to its pool.
/// </remarks>
internal sealed class KernelTenantConnectionInterceptor : DbConnectionInterceptor, IDbCommandInterceptor
{
    private const string SetTenantSql = $"SELECT pg_catalog.set_config('{TenantIsolationSql.TenantSetting}', @tenant, false)";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using var command = SetTenantCommand(connection, TenantOf(eventData));
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = SetTenantCommand(connection, TenantOf(eventData));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public override InterceptionResult ConnectionClosing(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State == ConnectionState.Open)
        {
            try
            {
                using var command = SetTenantCommand(connection, string.Empty);
                command.ExecuteNonQuery();
            }
            catch
            {
                EvictDirtyPoolConnection(connection);
                throw;
            }
        }

        return result;
    }

    public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State == ConnectionState.Open)
        {
            try
            {
                await using var command = SetTenantCommand(connection, string.Empty);
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            catch
            {
                EvictDirtyPoolConnection(connection);
                throw;
            }
        }

        return result;
    }

    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(eventData);
        ReleaseBrokenLeaseIfClosed(connection, eventData.Context);
        base.ConnectionFailed(connection, eventData);
    }

    public override Task ConnectionFailedAsync(
        DbConnection connection, ConnectionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(eventData);
        ReleaseBrokenLeaseIfClosed(connection, eventData.Context);
        return base.ConnectionFailedAsync(connection, eventData, cancellationToken);
    }

    public InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        AcquireContextLeaseIfOpen(command, eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        AcquireContextLeaseIfOpen(command, eventData.Context);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        AcquireContextLeaseIfOpen(command, eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        AcquireContextLeaseIfOpen(command, eventData.Context);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<object> ScalarExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        AcquireContextLeaseIfOpen(command, eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        AcquireContextLeaseIfOpen(command, eventData.Context);
        return ValueTask.FromResult(result);
    }

    public void CommandFailed(DbCommand command, CommandErrorEventData eventData)
    {
        if (command.Connection is { } conn)
        {
            ReleaseBrokenLeaseIfClosed(conn, eventData.Context);
        }
    }

    public Task CommandFailedAsync(
        DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (command.Connection is { } conn)
        {
            ReleaseBrokenLeaseIfClosed(conn, eventData.Context);
        }

        return Task.CompletedTask;
    }

    internal static void ForceResetAndClose(DbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var resetFailed = false;
        try
        {
            if (connection.State == ConnectionState.Open)
            {
                using var command = SetTenantCommand(connection, string.Empty);
                command.ExecuteNonQuery();
            }
        }
        catch (Exception)
        {
            resetFailed = true;
            EvictDirtyPoolConnection(connection);
        }
        finally
        {
            try
            {
                if (connection.State != ConnectionState.Closed)
                {
                    connection.Close();
                }
            }
            catch (Exception)
            {
                resetFailed = true;
            }

            if (resetFailed)
            {
                EvictDirtyPoolConnection(connection);
            }
        }
    }

    internal static async ValueTask ForceResetAndCloseAsync(DbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var resetFailed = false;
        try
        {
            if (connection.State == ConnectionState.Open)
            {
                await using var command = SetTenantCommand(connection, string.Empty);
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            resetFailed = true;
            EvictDirtyPoolConnection(connection);
        }
        finally
        {
            try
            {
                if (connection.State != ConnectionState.Closed)
                {
                    await connection.CloseAsync().ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                resetFailed = true;
            }

            if (resetFailed)
            {
                EvictDirtyPoolConnection(connection);
            }
        }
    }

    private static void AcquireContextLeaseIfOpen(DbCommand command, DbContext? context)
    {
        if (context is KernelDbContext { IsConnectionLeaseEnabled: true, IsConnectionLeased: false } kernelDb
            && command.Connection is { State: ConnectionState.Open }
            && !string.Equals(command.CommandText, SetTenantSql, StringComparison.Ordinal))
        {
            kernelDb.AcquireConnectionLease();
        }
    }

    private static void ReleaseBrokenLeaseIfClosed(DbConnection connection, DbContext? context)
    {
        if (connection.State != ConnectionState.Open && context is KernelDbContext kernelDb)
        {
            kernelDb.ReleaseBrokenConnectionLease();
        }
    }

    private static void EvictDirtyPoolConnection(DbConnection connection)
    {
        if (connection is NpgsqlConnection npgsqlConnection)
        {
            try
            {
                NpgsqlConnection.ClearPool(npgsqlConnection);
            }
            catch (Exception)
            {
                // Best-effort pool eviction when session reset fails.
            }
        }
    }

    /// <summary>The tenant id to set, or an empty value for a tenant-directory context.</summary>
    private static string TenantOf(ConnectionEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        return eventData.Context switch
        {
            KernelDbContext { Tenant: { } tenant } => tenant.Value.ToString(),
            KernelDbContext { IsTenantDirectory: true } => string.Empty,
            _ => throw new InvalidOperationException(
                "K-ID-2: a kernel connection was opened without a tenant. Create kernel contexts through KernelTenantDbContextFactory."),
        };
    }

    private static DbCommand SetTenantCommand(DbConnection connection, string tenant)
    {
        var command = connection.CreateCommand();
        command.CommandText = SetTenantSql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant";
        parameter.Value = tenant;
        command.Parameters.Add(parameter);
        return command;
    }
}
