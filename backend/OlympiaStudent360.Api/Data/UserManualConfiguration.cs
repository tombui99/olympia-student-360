using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;

namespace OlympiaStudent360.Api.Data;

public partial class AppDbContext
{
    public DbSet<UserManual> UserManuals { get; set; }

    private static void ConfigureUserManual(ModelBuilder model)
    {
        model.Entity<UserManual>(row =>
        {
            row.HasKey(manual => manual.Language);
            row.Property(manual => manual.Language).HasMaxLength(2);
            row.Property(manual => manual.Revision).IsConcurrencyToken();
            row.Property(manual => manual.ChaptersJson).HasColumnType("longtext");
            row.Property(manual => manual.UpdatedBy).HasMaxLength(255);
            row.HasData(new UserManual { Language = "en" }, new UserManual { Language = "vi" });
        });
    }
}
