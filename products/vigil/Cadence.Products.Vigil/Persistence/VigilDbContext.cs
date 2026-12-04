using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Vigil.Persistence;

/// <summary>Vigil-owned safety data and Merkle audit chain.</summary>
public sealed class VigilDbContext(DbContextOptions<VigilDbContext> options)
    : GxPModuleDbContext(options, VigilSchemaName)
{
    public const string VigilSchemaName = "vigil";

    internal DbSet<SafetyCase> SafetyCases => Set<SafetyCase>();

    internal DbSet<SaeReconciliation> SaeReconciliations => Set<SaeReconciliation>();

    internal DbSet<CecDossier> CecDossiers => Set<CecDossier>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var study = new ClinicalStudyIdConverter();
        var site = new ClinicalSiteIdConverter();
        modelBuilder.Entity<SafetyCase>(entity =>
        {
            entity.ToTable("safety_cases", VigilSchemaName);
            entity.Property(record => record.StudyKey).HasConversion(study);
            entity.Property(record => record.SiteKey).HasConversion(site);
            entity.Property(record => record.ParticipantKey).HasConversion(new ClinicalParticipantIdConverter());
            entity.HasIndex(record => new { record.TenantId, record.StudyKey, record.SiteKey, record.EventCode }).IsUnique();
        });
        modelBuilder.Entity<SaeReconciliation>(entity =>
        {
            entity.ToTable("sae_reconciliations", VigilSchemaName);
            entity.Property(record => record.StudyKey).HasConversion(study);
            entity.Property(record => record.SiteKey).HasConversion(site);
            entity.HasOne<SafetyCase>().WithMany().HasForeignKey(record => record.SafetyCaseId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CecDossier>(entity =>
        {
            entity.ToTable("cec_dossiers", VigilSchemaName);
            entity.Property(record => record.StudyKey).HasConversion(study);
            entity.Property(record => record.SiteKey).HasConversion(site);
            entity.HasOne<SafetyCase>().WithMany().HasForeignKey(record => record.SafetyCaseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(record => new { record.TenantId, record.StudyKey, record.SiteKey, record.DossierCode }).IsUnique();
        });

        modelBuilder.ConfigureGxPProductSignatureTokens();
        base.OnModelCreating(modelBuilder);
    }
}
