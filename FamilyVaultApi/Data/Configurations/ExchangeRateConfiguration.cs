using FamilyVaultApi.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyVaultApi.Data.Configurations
{
    public class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
    {
        public void Configure(EntityTypeBuilder<ExchangeRate> builder)
        {
            builder.ToTable("exchange_rates");

            builder.HasKey(r => new { r.RateDate, r.Currency });

            builder.Property(r => r.RateDate)
                .HasColumnName("rate_date")
                .HasColumnType("date");

            builder.Property(r => r.Currency)
                .HasColumnName("currency")
                .IsRequired()
                .IsUnicode(false)
                .IsFixedLength()
                .HasMaxLength(3);

            builder.Property(r => r.RatePerEur)
                .HasColumnName("rate_per_eur")
                .HasPrecision(18, 8);
        }
    }
}
