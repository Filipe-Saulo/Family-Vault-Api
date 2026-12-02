using FamilyVaultApi.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyVaultApi.Data.Configurations
{
    public class RecurringTransactionConfiguration : IEntityTypeConfiguration<RecurringTransaction>
    {
        public void Configure(EntityTypeBuilder<RecurringTransaction> builder)
        {
            builder.ToTable("recurring_transactions");

            builder.HasKey(r => r.RecurringTransactionId);
            builder.Property(r => r.RecurringTransactionId).HasColumnName("recurring_transaction_id").ValueGeneratedOnAdd();

            builder.Property(r => r.UserId)
                .HasColumnName("user_id")
                .IsRequired()
                .HasMaxLength(450);

            builder.Property(r => r.CategoryId).HasColumnName("category_id").IsRequired();
            builder.Property(r => r.TransactionTypeId).HasColumnName("transaction_type_id").IsRequired();

            builder.Property(r => r.Description)
                .HasColumnName("description")
                .IsRequired()
                .HasMaxLength(500);

            builder.Property(r => r.Amount)
                .HasColumnName("amount")
                .IsRequired()
                .HasPrecision(15, 2);

            builder.Property(r => r.Currency)
                .HasColumnName("currency")
                .IsRequired()
                .IsUnicode(false)
                .IsFixedLength()
                .HasMaxLength(3)
                .HasDefaultValue("BRL");

            builder.Property(r => r.DayRule)
                .HasColumnName("day_rule")
                .HasConversion<string>()
                .IsRequired()
                .HasMaxLength(20);

            builder.Property(r => r.DayValue).HasColumnName("day_value").IsRequired();
            builder.Property(r => r.StartDate).HasColumnName("start_date").IsRequired();
            builder.Property(r => r.EndDate).HasColumnName("end_date");

            builder.Property(r => r.Status)
                .HasColumnName("status")
                .HasConversion<string>()
                .IsRequired()
                .HasMaxLength(20);

            builder.Property(r => r.PausedReason)
                .HasColumnName("paused_reason")
                .HasConversion<string>()
                .HasMaxLength(30);

            builder.Property(r => r.NextOccurrenceDate).HasColumnName("next_occurrence_date");

            builder.Property(r => r.CreatedAt)
                .HasColumnName("created_at")
                .HasDefaultValueSql("CURRENT_TIMESTAMP");

            builder.Property(r => r.UpdatedAt)
                .HasColumnName("updated_at")
                .HasDefaultValueSql("CURRENT_TIMESTAMP"); // na alteração, o DatabaseContext.SaveChanges preenche

            // Indexes
            builder.HasIndex(r => r.UserId).HasDatabaseName("idx_recurring_transactions_user_id");
            builder.HasIndex(r => r.CategoryId).HasDatabaseName("idx_recurring_transactions_category_id");
            builder.HasIndex(r => r.TransactionTypeId).HasDatabaseName("idx_recurring_transactions_type_id");
            // Consulta do processor: Active com data vencida
            builder.HasIndex(r => new { r.Status, r.NextOccurrenceDate }).HasDatabaseName("idx_recurring_transactions_status_next");

            // Foreign keys
            builder.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .HasConstraintName("fk_recurring_transactions_user")
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(r => r.Category)
                .WithMany()
                .HasForeignKey(r => r.CategoryId)
                .HasConstraintName("fk_recurring_transactions_category")
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(r => r.TransactionType)
                .WithMany()
                .HasForeignKey(r => r.TransactionTypeId)
                .HasConstraintName("fk_recurring_transactions_type")
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
