using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Models;

namespace _3K.Infrastructure.Data;

/// <summary>
/// Grid Nakliye: şirketin kendi araç ve şoför tanımları (20261127_01_Arac_Sofor_Tanimlari.sql), Grid seferleri ve sevk
/// kayıtları (20261127_02_Grid_Seferleri.sql); betikler aynı şemayı kurar.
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

        modelBuilder.Entity<GridSeferi>(e =>
        {
            e.ToTable("GridSeferleri", table =>
            {
                // Değerler GridSeferDurum enum'uyla aynıdır.
                table.HasCheckConstraint("CK_GridSeferleri_Durum", "\"Durum\" IN (1, 2, 3)");
                // İrsaliye yalnız yola çıkışta kesilir: numara ve tarih birlikte dolar, numara ancak Yolda seferde vardır
                // ve Yolda seferde her zaman vardır (betik 42 eski Yolda seferleri numaralandırdıktan sonra kurar).
                table.HasCheckConstraint("CK_GridSeferleri_Irsaliye",
                    "(\"IrsaliyeNo\" IS NULL) = (\"IrsaliyeTarihi\" IS NULL) AND (\"IrsaliyeNo\" IS NOT NULL) = (\"Durum\" = 2)");
                table.HasCheckConstraint("CK_GridSeferleri_IrsaliyeRevizyonNo", "\"IrsaliyeRevizyonNo\" >= 0");
            });
            e.Property(p => p.SeferNo).HasMaxLength(GridSeferKurali.SeferNoEnFazla).IsRequired();
            e.Property(p => p.Durum).HasConversion<int>();
            e.Property(p => p.AracPlaka).HasMaxLength(AracPlakaKurali.EnFazlaUzunluk).IsRequired();
            e.Property(p => p.SoforAdSoyad).HasMaxLength(SoforKurali.AdSoyadEnFazla).IsRequired();
            e.Property(p => p.Aciklama).HasMaxLength(NakliyeTanimKurali.AciklamaEnFazla);
            e.Property(p => p.IptalGerekcesi).HasMaxLength(GridSeferKurali.GerekceEnFazla);
            e.Property(p => p.IrsaliyeNo).HasMaxLength(GridIrsaliyeKurali.IrsaliyeNoEnFazla);
            e.Property(p => p.IrsaliyeRevizyonNo).HasDefaultValue(0);
            e.Property(p => p.Version).IsRowVersion();
            // Aynı anda açılan iki sefer aynı numarayı alamaz; ikincisi 409 alır.
            e.HasIndex(p => p.SeferNo).IsUnique();
            // Aynı anda yola çıkan iki sefer aynı irsaliye numarasını alamaz; ikincisi 409 alır. Yola çıkmamış seferde boştur.
            e.HasIndex(p => p.IrsaliyeNo).IsUnique().HasFilter("\"IrsaliyeNo\" IS NOT NULL");
            e.HasIndex(p => p.Durum);
            // Araç ve şoför kartı silinmez; seferi olan kartın silinmesi veritabanında da engellenir.
            e.HasOne(p => p.Arac).WithMany().HasForeignKey(p => p.AracId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.Sofor).WithMany().HasForeignKey(p => p.SoforId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<GridSevkKaydi>(e =>
        {
            e.ToTable("GridSevkKayitlari", table =>
            {
                // Değerler GridSevkKaydiDurum ve GridSevkPartiTuru enum'larıyla aynıdır.
                table.HasCheckConstraint("CK_GridSevkKayitlari_Durum", "\"Durum\" IN (1, 2, 3, 4, 5)");
                table.HasCheckConstraint("CK_GridSevkKayitlari_PartiTuru", "\"PartiTuru\" IN (1, 2, 3, 4, 5, 6)");
                table.HasCheckConstraint("CK_GridSevkKayitlari_PartiNo", "\"PartiNo\" > 0");
                table.HasCheckConstraint(
                    "CK_GridSevkKayitlari_Miktar", "\"Miktar\" >= 0 AND \"TeslimAlinanMiktar\" >= 0 AND \"TeslimAlinanMiktar\" <= \"Miktar\"");
                // İrsaliyeye sonradan eklenen kayıt bir sefere bağlıdır ve eklenme anını taşır.
                table.HasCheckConstraint("CK_GridSevkKayitlari_IrsaliyeSonrasi",
                    "NOT \"IrsaliyeSonrasiEklendi\" OR (\"GridSeferiId\" IS NOT NULL AND \"SefereEklenmeTarihi\" IS NOT NULL)");
            });
            e.Property(p => p.Durum).HasConversion<int>();
            e.Property(p => p.PartiTuru).HasConversion<int>();
            e.Property(p => p.Miktar).HasPrecision(18, 4);
            e.Property(p => p.TeslimAlinanMiktar).HasPrecision(18, 4);
            // Betik kolonu sonradan da ekleyebilsin diye varsayılan false (var olan satırlar açık parti sayılır).
            e.Property(p => p.PartiKapandi).HasDefaultValue(false);
            e.Property(p => p.IrsaliyeSonrasiEklendi).HasDefaultValue(false);
            // Satırın aktif partisi (en büyük parti numarası) bu indeksle okunur.
            e.HasIndex(p => new { p.CekiSatiriId, p.PartiNo });
            // Seferi olan kayıt varken sefer silinemez; satır ya da proje silinirse bağ boşalır, kopyalar kalır.
            e.HasOne(p => p.GridSeferi).WithMany(s => s.Kayitlar).HasForeignKey(p => p.GridSeferiId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(p => p.CekiSatiri).WithMany().HasForeignKey(p => p.CekiSatiriId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(p => p.Proje).WithMany().HasForeignKey(p => p.ProjeId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
