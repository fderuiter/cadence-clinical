using System;

using Cadence.Testing.Persistence;

using FluentAssertions;

using Npgsql;

using Xunit;

namespace Cadence.UnitTests.Testing;

public sealed class DockerPostgresContainerTests
{
    [Fact]
    public void BuildRunArguments_BindsLoopbackEphemeralPortAndUsesPinnedPostgresImage()
    {
        var args = DockerPostgresContainer.BuildRunArguments("cadence-pg-test-1", "test-secret");

        args.Should().Equal(
            "run",
            "--detach",
            "--rm",
            "--name",
            "cadence-pg-test-1",
            "--publish",
            "127.0.0.1::5432",
            "--env",
            "POSTGRES_USER=postgres",
            "--env",
            "POSTGRES_PASSWORD=test-secret",
            "--env",
            "POSTGRES_DB=postgres",
            PostgresTestImage.Image);
    }

    [Theory]
    [InlineData("127.0.0.1:49154\n", 49154)]
    [InlineData("0.0.0.0:32768\n[::]:32768\n", 32768)]
    public void ParsePublishedHostPort_ExtractsHostPortFromDockerPortOutput(string output, int expectedPort)
    {
        DockerPostgresContainer.ParsePublishedHostPort(output).Should().Be(expectedPort);
    }

    [Theory]
    [InlineData("127.0.0.1:not-a-port")]
    [InlineData("127.0.0.1:0")]
    [InlineData("127.0.0.1:70000")]
    public void ParsePublishedHostPort_ThrowsOnMalformedPort(string output)
    {
        var act = () => DockerPostgresContainer.ParsePublishedHostPort(output);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void FormatConnectionString_PreservesPasswordAcrossSecondaryNpgsqlConnectionStringBuilders()
    {
        string connString = DockerPostgresContainer.FormatConnectionString(54321, "ephemeral-secret");

        var builder = new NpgsqlConnectionStringBuilder(connString);
        builder.Host.Should().Be("127.0.0.1");
        builder.Port.Should().Be(54321);
        builder.Database.Should().Be("postgres");
        builder.Username.Should().Be("postgres");
        builder.Password.Should().Be("ephemeral-secret");
        builder.PersistSecurityInfo.Should().BeTrue();
    }
}
