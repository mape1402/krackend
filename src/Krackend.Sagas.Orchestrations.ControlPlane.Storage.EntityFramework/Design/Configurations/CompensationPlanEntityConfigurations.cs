using System.Text.Json;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Entities;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.JsonModels;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Design.Configurations;

internal sealed class CompensationPlanEntityConfiguration : IEntityTypeConfiguration<CompensationPlanEntity>
{
    public void Configure(EntityTypeBuilder<CompensationPlanEntity> builder)
    {
        builder.ToTable("CompensationPlans");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.OrchestrationVersionId).HasConversion(new IdToBytesConverter());
        builder.HasIndex(x => x.OrchestrationVersionId).IsUnique();
        builder.HasOne<OrchestrationVersionEntity>()
            .WithMany()
            .HasForeignKey(x => x.OrchestrationVersionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CompensationStageDefinitionEntityConfiguration : IEntityTypeConfiguration<CompensationStageDefinitionEntity>
{
    public void Configure(EntityTypeBuilder<CompensationStageDefinitionEntity> builder)
    {
        builder.ToTable("CompensationStageDefinitions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.CompensationPlanId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.ForwardStageId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.InsertBeforeForwardStageId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.Key).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(2048).IsRequired(false);
        builder.Property(x => x.ExecutionCondition)
            .HasColumnName("ExecutionConditionJson")
            .HasConversion(
                value => JsonSerializer.Serialize(value, (JsonSerializerOptions)null),
                value => JsonSerializer.Deserialize<ExecutionConditionJsonModel>(value, (JsonSerializerOptions)null));
        builder.HasIndex(x => new { x.CompensationPlanId, x.Key }).IsUnique();
        builder.HasIndex(x => new { x.CompensationPlanId, x.Order });
        builder.HasIndex(x => new { x.CompensationPlanId, x.ForwardStageId }).IsUnique();
        builder.HasOne<CompensationPlanEntity>()
            .WithMany()
            .HasForeignKey(x => x.CompensationPlanId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CompensationTaskDefinitionEntityConfiguration : IEntityTypeConfiguration<CompensationTaskDefinitionEntity>
{
    public void Configure(EntityTypeBuilder<CompensationTaskDefinitionEntity> builder)
    {
        builder.ToTable("CompensationTaskDefinitions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.CompensationStageDefinitionId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.Key).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(2048).IsRequired(false);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(64).IsRequired();
        builder.Property(x => x.ExecutionMode).HasConversion<string>().HasMaxLength(64).IsRequired();
        builder.Property(x => x.ParallelGroupId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.InsertBeforeForwardTaskId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.OnErrorPolicy).HasConversion<string>().HasMaxLength(64).IsRequired();
        builder.Property(x => x.DispatchType).HasConversion<string>().HasMaxLength(64).IsRequired();
        Json(builder.Property(x => x.ExecutionCondition), "ExecutionConditionJson");
        Json(builder.Property(x => x.Transformation), "TransformationJson");
        Json(builder.Property(x => x.Configuration), "ConfigurationJson");
        Json(builder.Property(x => x.RetryPolicy), "RetryPolicyJson");
        Json(builder.Property(x => x.TimeoutPolicy), "TimeoutPolicyJson");
        builder.HasIndex(x => new { x.CompensationStageDefinitionId, x.Key }).IsUnique();
        builder.HasIndex(x => new { x.CompensationStageDefinitionId, x.Order });
        builder.HasOne<CompensationStageDefinitionEntity>()
            .WithMany()
            .HasForeignKey(x => x.CompensationStageDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CompensationParallelGroupDefinitionEntity>()
            .WithMany()
            .HasForeignKey(x => x.ParallelGroupId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void Json<T>(PropertyBuilder<T> property, string columnName) where T : class
        => property.HasColumnName(columnName).HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions)null),
            value => JsonSerializer.Deserialize<T>(value, (JsonSerializerOptions)null));
}

internal sealed class CompensationParallelGroupDefinitionEntityConfiguration : IEntityTypeConfiguration<CompensationParallelGroupDefinitionEntity>
{
    public void Configure(EntityTypeBuilder<CompensationParallelGroupDefinitionEntity> builder)
    {
        builder.ToTable("CompensationParallelGroups");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.CompensationStageDefinitionId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.ForwardParallelGroupId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.InsertBeforeForwardTaskId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.Name).HasMaxLength(256).IsRequired(false);
        builder.Property(x => x.JoinPolicy).HasConversion<string>().HasMaxLength(64).IsRequired();
        builder.Property(x => x.ExecutionCondition)
            .HasColumnName("ExecutionConditionJson")
            .HasConversion(
                value => JsonSerializer.Serialize(value, (JsonSerializerOptions)null),
                value => JsonSerializer.Deserialize<ExecutionConditionJsonModel>(value, (JsonSerializerOptions)null));
        builder.HasIndex(x => x.CompensationStageDefinitionId);
        builder.HasIndex(x => new { x.CompensationStageDefinitionId, x.Order });
        builder.HasIndex(x => new { x.CompensationStageDefinitionId, x.ForwardParallelGroupId }).IsUnique();
        builder.HasOne<CompensationStageDefinitionEntity>()
            .WithMany()
            .HasForeignKey(x => x.CompensationStageDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CompensationBranchRuleDefinitionEntityConfiguration : IEntityTypeConfiguration<CompensationBranchRuleDefinitionEntity>
{
    public void Configure(EntityTypeBuilder<CompensationBranchRuleDefinitionEntity> builder)
    {
        builder.ToTable("CompensationBranchRules");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.CompensationStageDefinitionId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.FromType).HasConversion<string>().HasMaxLength(64).IsRequired();
        builder.Property(x => x.FromId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.NavigateToType).HasConversion<string>().HasMaxLength(64).IsRequired();
        builder.Property(x => x.NavigateToId).HasConversion(new IdToBytesConverter());
        Json(builder.Property(x => x.Condition), "ConditionJson");
        builder.HasIndex(x => x.CompensationStageDefinitionId);
        builder.HasOne<CompensationStageDefinitionEntity>()
            .WithMany()
            .HasForeignKey(x => x.CompensationStageDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void Json<T>(PropertyBuilder<T> property, string columnName) where T : class
        => property.HasColumnName(columnName).HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions)null),
            value => JsonSerializer.Deserialize<T>(value, (JsonSerializerOptions)null));
}

internal sealed class CompensationRelationEntityConfiguration : IEntityTypeConfiguration<CompensationRelationEntity>
{
    public void Configure(EntityTypeBuilder<CompensationRelationEntity> builder)
    {
        builder.ToTable("CompensationRelations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.CompensationPlanId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.ForwardElementType).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ForwardElementId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.CompensationTaskId).HasConversion(new IdToBytesConverter());
        builder.Property(x => x.ActivationPolicy).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.HasIndex(x => new { x.CompensationPlanId, x.ForwardElementType, x.ForwardElementId });
        builder.HasIndex(x => x.CompensationTaskId);
        builder.HasIndex(x => new { x.CompensationPlanId, x.ForwardElementType, x.ForwardElementId, x.CompensationTaskId }).IsUnique();
        builder.HasOne<CompensationPlanEntity>()
            .WithMany()
            .HasForeignKey(x => x.CompensationPlanId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<CompensationTaskDefinitionEntity>()
            .WithMany()
            .HasForeignKey(x => x.CompensationTaskId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
