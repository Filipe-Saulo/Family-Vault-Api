using FamilyVaultApi.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyVaultApi.Data.Configurations
{
    public class RecurringOccurrenceConfiguration : IEntityTypeConfiguration<RecurringOccurrence>
    {
        public void Configure(EntityTypeBuilder<RecurringOccurrence> builder)
        {
            builder.ToTable("recurring_occurrences");

            builder.HasKey(o => o.RecurringOccurrenceId);
            builder.Property(o => o.RecurringOccurrenceId).HasColumnName("recurring_occurrence_id").ValueGeneratedOnAdd();

            builder.Property(o => o.RecurringTransactionId).HasColumnName("recurring_transaction_id").IsRequired();

            builder.Property(o => o.Period)
                .HasColumnName("period")
                .IsRequired()
                .IsUnicode(false)
                .IsFixedLength()
                .HasMaxLength(7);

            builder.Property(o => o.TransactionId).HasColumnName("transaction_id");

            builder.Property(o => o.CreatedAt)
                .HasColumnName("created_at")
                .HasDefaultValueSql("CURRENT_TIMESTAMP");

            // Barra o mês repetido (duas réplicas, reinício)
            builder.HasIndex(o => new { o.RecurringTransactionId, o.Period })
                .IsUnique()
                .HasDatabaseName("ux_recurring_occurrences_period");
            builder.HasIndex(o => o.TransactionId).HasDatabaseName("idx_recurring_occurrences_transaction_id");

            builder.HasOne(o => o.RecurringTransaction)
                .WithMany(r => r.Occurrences)
                .HasForeignKey(o => o.RecurringTransactionId)
                .HasConstraintName("fk_recurring_occurrences_recurring")
                .OnDelete(DeleteBehavior.Cascade);

            // Sem SET NULL no banco: o SQL Server recusa mais de um caminho de cascata a partir de tb_user.
            // Quem apaga a transação zera esta coluna antes (TransactionRepository, UserRepository, DemoSeeder).
            builder.HasOne(o => o.Transaction)
                .WithMany()
                .HasForeignKey(o => o.TransactionId)
                .HasConstraintName("fk_recurring_occurrences_transaction")
                .OnDelete(DeleteBehavior.ClientSetNull);
        }
    }
}
