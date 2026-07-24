using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SolidarityGrid.Domain.Entities;
using System;

namespace SolidarityGrid.Infrastructure.EntityConfigurations
{
    public class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
    {
        public void Configure(EntityTypeBuilder<Transaction> builder)
        {
            builder.ToTable("transactions");

            builder.HasKey(t => t.Id);

            builder.Property(t => t.Id)
                .ValueGeneratedNever();

            builder.Property(t => t.ExternalTransactionId)
                .IsRequired()
                .HasMaxLength(200);

            builder.HasIndex(t => t.ExternalTransactionId)
                .IsUnique();

            builder.Property(t => t.OwnerNode)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(t => t.Status)
                .HasConversion<string>()
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(t => t.CreatedAt)
                .IsRequired()
                .HasColumnType("timestamp with time zone")
                .HasDefaultValueSql("now()");

            builder.Property(t => t.UpdatedAt)
                .IsRequired()
                .HasColumnType("timestamp with time zone");

            builder.Property(t => t.ProcessingStartedAt)
                .HasColumnType("timestamp with time zone");

            builder.Property(t => t.LastProcessingUpdateAt)
                .HasColumnType("timestamp with time zone");
        }
    }
}