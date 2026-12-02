using FamilyVaultApi.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyVaultApi.Data.Configurations
{
    public class AssistantRequestConfiguration : IEntityTypeConfiguration<AssistantRequest>
    {
        public void Configure(EntityTypeBuilder<AssistantRequest> builder)
        {
            builder.ToTable("assistant_requests");

            builder.HasKey(a => a.AssistantRequestId);
            builder.Property(a => a.AssistantRequestId).HasColumnName("assistant_request_id").ValueGeneratedOnAdd();

            builder.Property(a => a.UserId)
                .HasColumnName("user_id")
                .IsRequired()
                .HasMaxLength(450);

            builder.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();

            // A contagem do dia lê por usuário e período
            builder.HasIndex(a => new { a.UserId, a.CreatedAt }).HasDatabaseName("idx_assistant_requests_user_created");

            builder.HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .HasConstraintName("fk_assistant_requests_user")
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
