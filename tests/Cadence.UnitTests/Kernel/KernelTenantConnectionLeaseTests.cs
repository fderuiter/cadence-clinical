using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Verifies that leased <see cref="KernelDbContext"/> instances always close and dispose their relational connection
/// and dispose the underlying <see cref="DbContext"/> across both <see cref="KernelDbContext.Dispose"/> and
/// <see cref="KernelDbContext.DisposeAsync"/> even when tenant session reset fails during teardown (K-ID-2, ADR-2668).
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelTenantConnectionLeaseTests
{
    /// <summary>
    /// Validates that synchronous <see cref="KernelDbContext.Dispose"/> closes and disposes the leased connection and
    /// disposes the <see cref="KernelDbContext"/> in guaranteed <c>finally</c> paths when tenant reset fails.
    /// @req:PRD-CRF-013
    /// </summary>
    [Theory(DisplayName = "KernelDbContext_Dispose_WhenTenantResetFails_DisposesConnectionAndContext")]
    [InlineData(true)]
    [InlineData(false)]
    [GxPRequirement("PRD-CRF-013")]
    [KernelRule("K-ID-2")]
    public void DisposeWhenTenantResetFailsDisposesConnectionAndContext(bool contextOwnsConnection)
    {
        var tenant = TenantId.New();
        var connection = new FaultingTenantResetDbConnection();
        var factory = new KernelTenantDbContextFactory(new StubKernelDbContextFactory(connection, contextOwnsConnection));

        var db = factory.Create(tenant);
        db.AcquireConnectionLease();

        db.IsConnectionLeased.Should().BeTrue();
        connection.State.Should().Be(ConnectionState.Open);
        connection.BoundTenant.Should().Be(tenant.Value.ToString());

        var act = () => db.Dispose();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Simulated tenant reset failure*");
        db.IsConnectionLeased.Should().BeFalse();
        connection.State.Should().Be(ConnectionState.Closed);
        connection.CloseCalls.Should().BeGreaterThan(0);
        connection.IsDisposed.Should().BeTrue();

        var accessAfterDispose = () => _ = db.Database.GetDbConnection();
        accessAfterDispose.Should().Throw<ObjectDisposedException>();
    }

    /// <summary>
    /// Validates that asynchronous <see cref="KernelDbContext.DisposeAsync"/> closes and disposes the leased connection
    /// and disposes the <see cref="KernelDbContext"/> in guaranteed <c>finally</c> paths when tenant reset fails.
    /// @req:PRD-CRF-013
    /// </summary>
    [Theory(DisplayName = "KernelDbContext_DisposeAsync_WhenTenantResetFails_DisposesConnectionAndContext")]
    [InlineData(true)]
    [InlineData(false)]
    [GxPRequirement("PRD-CRF-013")]
    [KernelRule("K-ID-2")]
    public async Task DisposeAsyncWhenTenantResetFailsDisposesConnectionAndContext(bool contextOwnsConnection)
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var connection = new FaultingTenantResetDbConnection();
        var factory = new KernelTenantDbContextFactory(new StubKernelDbContextFactory(connection, contextOwnsConnection));

        var db = await factory.CreateLeasedAsync(tenant, ct);

        db.IsConnectionLeased.Should().BeTrue();
        connection.State.Should().Be(ConnectionState.Open);
        connection.BoundTenant.Should().Be(tenant.Value.ToString());

        var act = async () => await db.DisposeAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Simulated tenant reset failure*");
        db.IsConnectionLeased.Should().BeFalse();
        connection.State.Should().Be(ConnectionState.Closed);
        connection.CloseAsyncCalls.Should().BeGreaterThan(0);
        connection.IsAsyncDisposed.Should().BeTrue();
        connection.IsDisposed.Should().BeTrue();

        var accessAfterDispose = () => _ = db.Database.GetDbConnection();
        accessAfterDispose.Should().Throw<ObjectDisposedException>();
    }

    /// <summary>
    /// Validates that a healthy leased context opened through <see cref="KernelDbContext.AcquireConnectionLease"/>
    /// binds the tenant once on open and clears it once on synchronous <see cref="KernelDbContext.Dispose"/>
    /// with a single <c>Close</c> call and no emergency double-close fallback.
    /// @req:PRD-CRF-013
    /// </summary>
    [Fact(DisplayName = "KernelDbContext_Dispose_WhenHealthy_ResetsTenantOnceAndClosesOnce")]
    [GxPRequirement("PRD-CRF-013")]
    [KernelRule("K-ID-2")]
    public void DisposeWhenHealthyResetsTenantOnceAndClosesOnce()
    {
        var tenant = TenantId.New();
        var syncConnection = new FaultingTenantResetDbConnection { FailOnReset = false };
        var syncFactory = new KernelTenantDbContextFactory(new StubKernelDbContextFactory(syncConnection, contextOwnsConnection: false));
        using (var syncDb = syncFactory.Create(tenant))
        {
            syncDb.AcquireConnectionLease();
            syncDb.IsConnectionLeased.Should().BeTrue();
            syncConnection.BoundTenant.Should().Be(tenant.Value.ToString());
        }

        syncConnection.State.Should().Be(ConnectionState.Closed);
        syncConnection.CloseCalls.Should().Be(1);
        syncConnection.CloseAsyncCalls.Should().Be(0);
        syncConnection.ResetCalls.Should().Be(1);
        syncConnection.BoundTenant.Should().BeEmpty();
    }

    /// <summary>
    /// Validates that a healthy leased context opened through <see cref="KernelTenantDbContextFactory.CreateLeasedAsync"/>
    /// binds the tenant once on open and clears it once on asynchronous <see cref="KernelDbContext.DisposeAsync"/>
    /// with a single <c>CloseAsync</c> call and no emergency double-close fallback.
    /// @req:PRD-CRF-013
    /// </summary>
    [Fact(DisplayName = "KernelDbContext_DisposeAsync_WhenHealthy_ResetsTenantOnceAndClosesOnce")]
    [GxPRequirement("PRD-CRF-013")]
    [KernelRule("K-ID-2")]
    public async Task DisposeAsyncWhenHealthyResetsTenantOnceAndClosesOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();

        var asyncConnection = new FaultingTenantResetDbConnection { FailOnReset = false };
        var asyncFactory = new KernelTenantDbContextFactory(new StubKernelDbContextFactory(asyncConnection, contextOwnsConnection: false));
        await using (var asyncDb = await asyncFactory.CreateLeasedAsync(tenant, ct))
        {
            asyncDb.IsConnectionLeased.Should().BeTrue();
            asyncConnection.BoundTenant.Should().Be(tenant.Value.ToString());
        }

        asyncConnection.State.Should().Be(ConnectionState.Closed);
        asyncConnection.CloseAsyncCalls.Should().Be(1);
        asyncConnection.CloseCalls.Should().Be(0);
        asyncConnection.ResetCalls.Should().Be(1);
        asyncConnection.BoundTenant.Should().BeEmpty();
    }

    private sealed class StubKernelDbContextFactory(DbConnection connection, bool contextOwnsConnection)
        : IDbContextFactory<KernelDbContext>
    {
        private static readonly KernelTenantConnectionInterceptor Interceptor = new();

        public KernelDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<KernelDbContext>()
                .UseNpgsql(connection, contextOwnsConnection: contextOwnsConnection)
                .AddInterceptors(Interceptor)
                .Options;
            return new KernelDbContext(options);
        }

        public Task<KernelDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FaultingTenantResetDbConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        private string _connectionString = "Host=localhost;Database=kernel_lease_unit_test";

        public bool FailOnReset { get; init; } = true;

        public string BoundTenant { get; private set; } = string.Empty;

        public int CloseCalls { get; private set; }

        public int CloseAsyncCalls { get; private set; }

        public int ResetCalls { get; private set; }

        public bool IsDisposed { get; private set; }

        public bool IsAsyncDisposed { get; private set; }

        [AllowNull]
        public override string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = value ?? string.Empty;
        }

        public override string Database => "main";

        public override string DataSource => ":memory:";

        public override string ServerVersion => "3.0";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

        public override void Open() => _state = ConnectionState.Open;

        public override Task OpenAsync(CancellationToken cancellationToken)
        {
            _state = ConnectionState.Open;
            return Task.CompletedTask;
        }

        public override void Close()
        {
            CloseCalls++;
            _state = ConnectionState.Closed;
        }

        public override Task CloseAsync()
        {
            CloseAsyncCalls++;
            _state = ConnectionState.Closed;
            return Task.CompletedTask;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => new FaultingTenantResetDbCommand(this);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                IsDisposed = true;
                _state = ConnectionState.Closed;
            }

            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            IsAsyncDisposed = true;
            IsDisposed = true;
            _state = ConnectionState.Closed;
            return ValueTask.CompletedTask;
        }

        internal void ApplyTenantSetting(string tenant)
        {
            if (tenant.Length == 0)
            {
                if (FailOnReset)
                {
                    // Leave connection State == Open to model a SQL-level reset error where the active session stays open.
                    throw new InvalidOperationException("Simulated tenant reset failure during ConnectionClosing.");
                }

                ResetCalls++;
                BoundTenant = string.Empty;
                return;
            }

            BoundTenant = tenant;
        }
    }

    private sealed class FaultingTenantResetDbCommand(FaultingTenantResetDbConnection owner) : DbCommand
    {
        private readonly SimpleParameterCollection _parameters = new();
        private string _commandText = string.Empty;

        [AllowNull]
        public override string CommandText
        {
            get => _commandText;
            set => _commandText = value ?? string.Empty;
        }

        public override int CommandTimeout { get; set; } = 30;

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; } = owner;

        protected override DbParameterCollection DbParameterCollection => _parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery()
        {
            var tenant = _parameters.Count > 0 ? Convert.ToString(_parameters[0].Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;
            owner.ApplyTenantSetting(tenant);
            return 1;
        }

        public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) =>
            Task.FromResult(ExecuteNonQuery());

        public override object? ExecuteScalar() => ExecuteNonQuery();

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new SimpleDbParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            throw new NotSupportedException();
    }

    private sealed class SimpleDbParameter : DbParameter
    {
        private string _parameterName = string.Empty;
        private string _sourceColumn = string.Empty;

        public override DbType DbType { get; set; } = DbType.String;

        public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;

        public override bool IsNullable { get; set; }

        [AllowNull]
        public override string ParameterName
        {
            get => _parameterName;
            set => _parameterName = value ?? string.Empty;
        }

        public override int Size { get; set; }

        [AllowNull]
        public override string SourceColumn
        {
            get => _sourceColumn;
            set => _sourceColumn = value ?? string.Empty;
        }

        public override bool SourceColumnNullMapping { get; set; }

        public override object? Value { get; set; }

        public override void ResetDbType() => DbType = DbType.String;
    }

    private sealed class SimpleParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];

        public override int Count => _items.Count;

        public override object SyncRoot => ((ICollection)_items).SyncRoot;

        public override int Add(object value)
        {
            _items.Add((DbParameter)value);
            return _items.Count - 1;
        }

        public override void AddRange(Array values)
        {
            foreach (DbParameter item in values)
            {
                _items.Add(item);
            }
        }

        public override void Clear() => _items.Clear();

        public override bool Contains(object value) => value is DbParameter p && _items.Contains(p);

        public override bool Contains(string value) => IndexOf(value) >= 0;

        public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);

        public override IEnumerator GetEnumerator() => _items.GetEnumerator();

        public override int IndexOf(object value) => value is DbParameter p ? _items.IndexOf(p) : -1;

        public override int IndexOf(string parameterName) =>
            _items.FindIndex(p => string.Equals(p.ParameterName, parameterName, StringComparison.Ordinal));

        public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);

        public override void Remove(object value)
        {
            if (value is DbParameter p)
            {
                _items.Remove(p);
            }
        }

        public override void RemoveAt(int index) => _items.RemoveAt(index);

        public override void RemoveAt(string parameterName)
        {
            var idx = IndexOf(parameterName);
            if (idx >= 0)
            {
                _items.RemoveAt(idx);
            }
        }

        protected override DbParameter GetParameter(int index) => _items[index];

        protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];

        protected override void SetParameter(int index, DbParameter value) => _items[index] = value;

        protected override void SetParameter(string parameterName, DbParameter value) =>
            _items[IndexOf(parameterName)] = value;
    }
}
