using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Models;

namespace _3K.Infrastructure.Data;

/// <summary>
/// Grid Nakliye: şirketin kendi araç ve şoför tanımları (20261127_01_Arac_Sofor_Tanimlari.sql aynı şemayı kurar).
/// </summary>
internal static class GridNakliyeModelBuilderExtensions
{
    public static void ConfigureGridNakliyeModule(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Arac>(e =>
        {
            e.ToTable("Araclar", table =>
            {
                // Değerler AracTipi enum'uyla aynıdır; yeni tip eklenirse kısıt da betikle genişletilir.
                table.HasCheckConstraint("CK_Araclar_AracTipi", "\"AracTipi\" IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_Araclar_AzamiYukKg_Pozitif", "\"AzamiYukKg\" IS NULL OR \"AzamiYukKg\" > 0");
            });
            e.Property(p => p.Plaka).HasMaxLength(AracPlakaKurali.EnFazlaUzunluk).IsRequired();
            e.Property(p => p.AracTipi).HasConversion<int>();
            e.Property(p => p.MarkaModel).HasMaxLength(AracKurali.MarkaModelEnFazla);
            e.Property(p => p.AzamiYukKg).HasPrecision(18, AracKurali.AzamiYukOndalikBasamak);
            e.Property(p => p.Aciklama).HasMaxLength(NakliyeTanimKurali.AciklamaEnFazla);
            e.Property(p => p.Aktif).HasDefaultValue(true);
            // Npgsql, uint + IsRowVersion eşleşmesini PostgreSQL xmin sistem kolonuna map eder.
            e.Property(p => p.Version).IsRowVersion();
            // Plaka normalize saklanır; aynı araç ikinci kez (pasif olsa da) açılamaz.
            e.HasIndex(p => p.Plaka).IsUnique();
        });

        modelBuilder.Entity<Sofor>(e =>
        {
            e.ToTable("Soforler", table =>
            {
                // Şifreli değer ve son iki hane birlikte dolar, birlikte boşalır.
                table.HasCheckConstraint(
                    "CK_Soforler_Kimlik_Birlikte", "(\"TcKimlikNoSifreli\" IS NULL) = (\"TcKimlikNoSonIki\" IS NULL)");
                table.HasCheckConstraint(
                    "CK_Soforler_TcKimlikNoSonIki_Rakam", "\"TcKimlikNoSonIki\" IS NULL OR \"TcKimlikNoSonIki\" ~ '^[0-9]{2}$'");
            });
            e.Property(p => p.AdSoyad).HasMaxLength(SoforKurali.AdSoyadEnFazla).IsRequired();
            // TcKimlikNoSifreli sınırsız metindir (şifreli değerin uzunluğu anahtar halkasına bağlıdır).
            e.Property(p => p.TcKimlikNoSonIki).HasMaxLength(TcKimlikNoKurali.GorunenHane).IsFixedLength();
            e.Property(p => p.Aciklama).HasMaxLength(NakliyeTanimKurali.AciklamaEnFazla);
            e.Property(p => p.Aktif).HasDefaultValue(true);
            e.Property(p => p.Version).IsRowVersion();
        });
    }
}
