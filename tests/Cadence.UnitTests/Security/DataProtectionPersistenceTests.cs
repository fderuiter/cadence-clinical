using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Xml.Linq;

using Cadence.Security.DataProtection;
using Cadence.Security.DependencyInjection;
using Cadence.Telemetry;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Security;

public sealed class DataProtectionPersistenceTests
{
    private const string SharedPurpose = "cadence.dataprotection.persistence.v1";

    [Fact]
    public async Task AllEighteenHosts_IsolateApplicationDiscriminatorsAndDefaultToInMemoryRepositoryInOfflineTests()
    {
        var discriminators = new Dictionary<string, string>(StringComparer.Ordinal);

        using (var gatewayFactory = CreateEphemeralGatewayFactory())
        {
            var dpOptions = gatewayFactory.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value;
            var keyOptions = gatewayFactory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;

            dpOptions.ApplicationDiscriminator.Should().Be("Cadence.Apps.Gateway");
            keyOptions.XmlRepository.Should().BeOfType<InMemoryXmlRepository>();
            keyOptions.XmlEncryptor.Should().BeNull();
            discriminators["gateway"] = dpOptions.ApplicationDiscriminator!;
        }

        foreach (var (name, boot) in ServiceHosts.All)
        {
            await using var host = boot(null);
            var env = host.Services.GetRequiredService<IHostEnvironment>();
            var dpOptions = host.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value;
            var keyOptions = host.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;

            dpOptions.ApplicationDiscriminator.Should().Be(env.ApplicationName, name);
            keyOptions.XmlRepository.Should().BeOfType<InMemoryXmlRepository>(name);
            keyOptions.XmlEncryptor.Should().BeNull(name);
            discriminators[name] = dpOptions.ApplicationDiscriminator!;
        }

        discriminators.Should().HaveCount(18);
        discriminators.Values.Should().OnlyHaveUniqueItems("every service host must isolate its Data Protection key ring via SetApplicationName");
    }

    [Fact]
    public async Task GatewayDesignerAndBackendHosts_PersistEncryptedKeysAndDecryptAcrossRestartsWithoutDatabaseForStatelessHosts()
    {
        using var volume = new TempDirectory();

        string gatewayCiphertext;
        using (var gatewayFirst = CreatePersistentGatewayFactory(volume.Path, TestSecurityContext.DataProtectionKeyBase64))
        {
            using var client = gatewayFirst.CreateClient();
            (await client.GetAsync("/healthz/live", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);

            var protector = gatewayFirst.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            gatewayCiphertext = protector.Protect("gateway-state-across-restart");
        }

        using (var gatewayRestarted = CreatePersistentGatewayFactory(volume.Path, TestSecurityContext.DataProtectionKeyBase64))
        {
            var protector = gatewayRestarted.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            protector.Unprotect(gatewayCiphertext).Should().Be("gateway-state-across-restart");
        }

        string designerCiphertext;
        using (var designerFirst = CreatePersistentDesignerFactory(volume.Path, TestSecurityContext.DataProtectionKeyBase64))
        {
            using var client = designerFirst.CreateClient();
            (await client.GetAsync("/healthz/live", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await client.GetAsync("/healthz/ready", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);

            var protector = designerFirst.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            designerCiphertext = protector.Protect("designer-state-across-restart");
        }

        using (var designerRestarted = CreatePersistentDesignerFactory(volume.Path, TestSecurityContext.DataProtectionKeyBase64))
        {
            var protector = designerRestarted.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            protector.Unprotect(designerCiphertext).Should().Be("designer-state-across-restart");
        }

        string platformHostCiphertext;
        using (var platformHostFirst = CreatePersistentPlatformHostFactory(volume.Path, TestSecurityContext.DataProtectionKeyBase64))
        {
            var protector = platformHostFirst.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            platformHostCiphertext = protector.Protect("platform-host-state-across-restart");
        }

        using (var platformHostRestarted = CreatePersistentPlatformHostFactory(volume.Path, TestSecurityContext.DataProtectionKeyBase64))
        {
            var protector = platformHostRestarted.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            protector.Unprotect(platformHostCiphertext).Should().Be("platform-host-state-across-restart");
        }

        var xmlFiles = Directory.GetFiles(volume.Path, "key-*.xml", SearchOption.AllDirectories);
        xmlFiles.Should().HaveCount(3, "gateway, designer, and platform-host each persist an encrypted XML key ring in their per-service subdirectory");

        foreach (string xmlFile in xmlFiles)
        {
            AssertXmlKeyFileIsEncryptedAtRest(xmlFile);
        }
    }

    [Fact]
    public void CrossServicePayloads_FailDecryptionEvenWhenSharingKeyDirectoryAndMasterKey()
    {
        using var sharedRingDir = new TempDirectory();

        using var gateway = CreatePersistentGatewayFactory(
            sharedRingDir.Path,
            TestSecurityContext.DataProtectionKeyBase64,
            isolateByApplicationName: false);
        using var designer = CreatePersistentDesignerFactory(
            sharedRingDir.Path,
            TestSecurityContext.DataProtectionKeyBase64,
            isolateByApplicationName: false);
        using var platformHost = CreatePersistentPlatformHostFactory(
            sharedRingDir.Path,
            TestSecurityContext.DataProtectionKeyBase64,
            isolateByApplicationName: false);

        var gatewayProtector = gateway.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
        var designerProtector = designer.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
        var platformHostProtector = platformHost.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);

        string gatewayPayload = gatewayProtector.Protect("gateway-only-secret");
        string designerPayload = designerProtector.Protect("designer-only-secret");
        string platformHostPayload = platformHostProtector.Protect("platform-host-only-secret");

        Action designerReadsGateway = () => designerProtector.Unprotect(gatewayPayload);
        Action platformHostReadsGateway = () => platformHostProtector.Unprotect(gatewayPayload);
        Action gatewayReadsDesigner = () => gatewayProtector.Unprotect(designerPayload);
        Action platformHostReadsDesigner = () => platformHostProtector.Unprotect(designerPayload);
        Action gatewayReadsPlatformHost = () => gatewayProtector.Unprotect(platformHostPayload);
        Action designerReadsPlatformHost = () => designerProtector.Unprotect(platformHostPayload);

        designerReadsGateway.Should().Throw<CryptographicException>();
        platformHostReadsGateway.Should().Throw<CryptographicException>();
        gatewayReadsDesigner.Should().Throw<CryptographicException>();
        platformHostReadsDesigner.Should().Throw<CryptographicException>();
        gatewayReadsPlatformHost.Should().Throw<CryptographicException>();
        designerReadsPlatformHost.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void SharedTelemetryAndSecurityWiring_SetApplicationNameAndIsolateStandaloneServiceRings()
    {
        var firstBuilder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = "Cadence.Service.Alpha" });
        firstBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
            [CadenceHttpHardening.AllowedHostsKey] = "localhost",
            [CadenceDataProtectionOptions.UseEphemeralKeysConfigurationKey] = "true",
        });
        firstBuilder.AddCadenceWebDefaults();
        firstBuilder.Services.AddCadenceSecurity();

        var secondBuilder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = "Cadence.Service.Beta" });
        secondBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
            [CadenceHttpHardening.AllowedHostsKey] = "localhost",
            [CadenceDataProtectionOptions.UseEphemeralKeysConfigurationKey] = "true",
        });
        secondBuilder.AddCadenceWebDefaults();
        secondBuilder.Services.AddCadenceSecurity();

        using var firstApp = firstBuilder.Build();
        using var secondApp = secondBuilder.Build();

        firstApp.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator
            .Should().Be("Cadence.Service.Alpha");
        secondApp.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator
            .Should().Be("Cadence.Service.Beta");
    }

    [Fact]
    public void AesGcmXmlEncryption_StoresCiphertextOnlyAndRejectsWrongMasterKeyOrTampering()
    {
        const string rawSecretValue = "PLAINTEXT-MASTER-KEY-MATERIAL-NEVER-WRITE-TO-DISK"; // pragma: allowlist secret
        var plaintextElement = new XElement(
            "masterKey",
            new XAttribute("requiresEncryption", "true"),
            new XElement("value", rawSecretValue));

        var encryptor = new AesGcmXmlEncryptor(TestSecurityContext.DataProtectionKeyBase64);
        var encryptedInfo = encryptor.Encrypt(plaintextElement);

        encryptedInfo.DecryptorType.Should().Be(typeof(AesGcmXmlDecryptor));
        string serializedXml = encryptedInfo.EncryptedElement.ToString(SaveOptions.DisableFormatting);
        serializedXml.Should().NotContain(rawSecretValue);
        serializedXml.Should().Contain("<value>v1:");

        using var validServices = BuildDecryptorServices(TestSecurityContext.DataProtectionKeyBase64);
        var validDecryptor = new AesGcmXmlDecryptor(validServices);
        var roundTripped = validDecryptor.Decrypt(encryptedInfo.EncryptedElement);
        roundTripped.Element("value")?.Value.Should().Be(rawSecretValue);

        using var wrongKeyServices = BuildDecryptorServices(TestSecurityContext.AlternateDataProtectionKeyBase64);
        var wrongKeyDecryptor = new AesGcmXmlDecryptor(wrongKeyServices);
        Action decryptWithWrongKey = () => wrongKeyDecryptor.Decrypt(encryptedInfo.EncryptedElement);
        decryptWithWrongKey.Should().Throw<CryptographicException>();

        XNamespace encNs = "http://schemas.asp.net/2015/03/dataProtection";
        var tamperedElement = new XElement(encryptedInfo.EncryptedElement);
        var valueElement = tamperedElement.Element(encNs + "value")!;
        byte[] rawEnvelope = Convert.FromBase64String(valueElement.Value["v1:".Length..]);
        rawEnvelope[^1] ^= 0xFF;
        valueElement.Value = $"v1:{Convert.ToBase64String(rawEnvelope)}";

        Action decryptTampered = () => validDecryptor.Decrypt(tamperedElement);
        decryptTampered.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void PersistedKeyRing_CannotUnprotectPayloadsAfterRestartWithWrongMasterKey()
    {
        using var volume = new TempDirectory();
        string protectedPayload;

        using (var initialHost = CreatePersistentDesignerFactory(volume.Path, TestSecurityContext.DataProtectionKeyBase64))
        {
            var protector = initialHost.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            protectedPayload = protector.Protect("sensitive-clinical-cookie");
        }

        using var wrongKeyHost = CreatePersistentDesignerFactory(volume.Path, TestSecurityContext.AlternateDataProtectionKeyBase64);
        var wrongKeyProtector = wrongKeyHost.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);

        Action unprotectWithWrongMasterKey = () => wrongKeyProtector.Unprotect(protectedPayload);
        unprotectWithWrongMasterKey.Should().Throw<CryptographicException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-valid-base64!!!")] // pragma: allowlist secret
    [InlineData("AAECAwQFBgcICQoLDA0ODw==")] // 16 bytes instead of 32; pragma: allowlist secret
    public void PersistentHostStartup_WithoutValidMasterKey_FailsClosedWithoutLeakingSecret(string invalidKey)
    {
        using var volume = new TempDirectory();

        using (var gateway = new StartupValidationFactory<Cadence.Apps.Gateway.Program>(builder => builder
            .UseEnvironment(Environments.Development)
            .UseSetting("OIDC_AUTHORITY", "https://keycloak.test/realms/cadence")
            .UseSetting("OIDC_AUDIENCE", "cadence-api")
            .UseTestGatewaySecret()
            .UsePersistentDataProtection(volume.Path, invalidKey)))
        {
            AssertMasterKeyValidationFailure(gateway.ValidateStartup(), invalidKey);
        }

        using (var designer = new StartupValidationFactory<Cadence.Apps.Designer.Program>(builder => builder
            .UseTestGatewaySecret()
            .UsePersistentDataProtection(volume.Path, invalidKey)))
        {
            AssertMasterKeyValidationFailure(designer.ValidateStartup(), invalidKey);
        }

        using var kernel = new StartupValidationFactory<Cadence.Kernel.Host.Program>(builder => builder
            .UseTestGatewaySecret()
            .UseTestPostgresConnectionString()
            .UseTestBiometricLivenessKey()
            .UsePersistentDataProtection(volume.Path, invalidKey));
        AssertMasterKeyValidationFailure(kernel.ValidateStartup(), invalidKey);
    }

    [Fact]
    public async Task NonTestHost_DefaultsToPersistentModeAndFailsStartupWhenMasterKeyIsUnset()
    {
        using var volume = new TempDirectory();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = "Cadence.Apps.ProductionProbe",
            EnvironmentName = Environments.Production,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
            [CadenceHttpHardening.AllowedHostsKey] = "localhost",
            [CadenceDataProtectionOptions.KeysPathConfigurationKey] = volume.Path,
        });
        builder.AddCadenceWebDefaults();
        builder.Services.AddCadenceSecurity();

        await using var app = builder.Build();
        Func<Task> startAsync = () => app.StartAsync(TestContext.Current.CancellationToken);

        var ex = (await startAsync.Should().ThrowAsync<OptionsValidationException>()).Which;
        ex.Message.Should().Contain(CadenceDataProtectionOptions.MasterKeyConfigurationKey);
        Directory.EnumerateFileSystemEntries(volume.Path).Should().BeEmpty();
    }

    [Fact]
    public void OfflineTestHosts_WriteNothingToConfiguredDiskPathWhenEphemeral()
    {
        using var untouchedDir = new TempDirectory();

        using (var validationFactory = new StartupValidationFactory<Cadence.Apps.Designer.Program>(builder => builder
            .UseSetting(CadenceDataProtectionOptions.KeysPathConfigurationKey, untouchedDir.Path)
            .UseTestGatewaySecret()))
        {
            validationFactory.ValidateStartup().Should().BeNull();
        }

        using (var webFactory = new WebApplicationFactory<Cadence.Apps.Designer.Program>().WithWebHostBuilder(builder => builder
            .UseSetting(CadenceDataProtectionOptions.KeysPathConfigurationKey, untouchedDir.Path)
            .UseTestGatewaySecret()))
        {
            var protector = webFactory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(SharedPurpose);
            string protectedValue = protector.Protect("ephemeral-test-payload");
            protector.Unprotect(protectedValue).Should().Be("ephemeral-test-payload");
        }

        Directory.EnumerateFileSystemEntries(untouchedDir.Path).Should().BeEmpty(
            "offline StartupValidationFactory and TestServer hosts must keep keys in memory and write nothing to host disk");
    }

    private static void AssertMasterKeyValidationFailure(Exception? startupException, string invalidKey)
    {
        var ex = startupException.Should().BeOfType<OptionsValidationException>().Which;
        ex.Message.Should().Contain(CadenceDataProtectionOptions.MasterKeyConfigurationKey);
        if (!string.IsNullOrWhiteSpace(invalidKey))
        {
            ex.Message.Should().NotContain(invalidKey);
            ex.Failures.Should().AllSatisfy(failure => failure.Should().NotContain(invalidKey));
        }
    }

    private static void AssertXmlKeyFileIsEncryptedAtRest(string xmlFilePath)
    {
        string rawXml = File.ReadAllText(xmlFilePath);
        var doc = XDocument.Parse(rawXml);
        XNamespace encNs = "http://schemas.asp.net/2015/03/dataProtection";

        var encryptedSecret = doc.Descendants(encNs + "encryptedSecret").SingleOrDefault();
        encryptedSecret.Should().NotBeNull($"{Path.GetFileName(xmlFilePath)} must store encryptedSecret XML element");
        encryptedSecret!.Attribute("decryptorType")?.Value.Should().Contain(nameof(AesGcmXmlDecryptor));

        var encryptedKey = encryptedSecret.Element(encNs + "encryptedKey");
        encryptedKey.Should().NotBeNull();
        encryptedKey!.Element(encNs + "keyId")?.Value.Should().HaveLength(16);
        encryptedKey.Element(encNs + "value")?.Value.Should().StartWith("v1:");

        doc.Descendants().Where(static e => string.Equals(e.Name.LocalName, "masterKey", StringComparison.Ordinal))
            .Should().BeEmpty("plaintext <masterKey> XML elements must never be written to volume storage");
    }

    private static ServiceProvider BuildDecryptorServices(string masterKeyBase64)
    {
        var services = new ServiceCollection();
        services.Configure<CadenceDataProtectionOptions>(options => options.EncryptionKeyBase64 = masterKeyBase64);
        return services.BuildServiceProvider();
    }

    private static WebApplicationFactory<Cadence.Apps.Gateway.Program> CreateEphemeralGatewayFactory() =>
        new WebApplicationFactory<Cadence.Apps.Gateway.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(Environments.Development)
            .UseSetting("OIDC_AUTHORITY", "https://keycloak.test/realms/cadence")
            .UseSetting("OIDC_AUDIENCE", "cadence-api")
            .UseTestGatewaySecret());

    private static WebApplicationFactory<Cadence.Apps.Gateway.Program> CreatePersistentGatewayFactory(
        string keysDirectory,
        string masterKeyBase64,
        bool isolateByApplicationName = true) =>
        new WebApplicationFactory<Cadence.Apps.Gateway.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(Environments.Development)
            .UseSetting("OIDC_AUTHORITY", "https://keycloak.test/realms/cadence")
            .UseSetting("OIDC_AUDIENCE", "cadence-api")
            .UseTestGatewaySecret()
            .UsePersistentDataProtection(keysDirectory, masterKeyBase64, isolateByApplicationName));

    private static WebApplicationFactory<Cadence.Apps.Designer.Program> CreatePersistentDesignerFactory(
        string keysDirectory,
        string masterKeyBase64,
        bool isolateByApplicationName = true) =>
        new WebApplicationFactory<Cadence.Apps.Designer.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UsePersistentDataProtection(keysDirectory, masterKeyBase64, isolateByApplicationName));

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePersistentPlatformHostFactory(
        string keysDirectory,
        string masterKeyBase64,
        bool isolateByApplicationName = true) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestPostgresConnectionString()
            .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
            .UseTestBiometricLivenessKey()
            .UseTestBeaconComprehensionKey()
            .UsePersistentDataProtection(keysDirectory, masterKeyBase64, isolateByApplicationName));

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cadence-dp-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
