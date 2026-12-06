using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Infrastructure.Data;

namespace _3K.Application.Tests;

/// <summary>
/// Kalite kontrol maddesi tanımlarının test tohumu (C-20): 49 numaralı betiğin yazdığı beş başlangıç maddesiyle aynı kimlik
/// (1–5), sıra ve metinler. Bellek içi UoW'ye ve izole PostgreSQL bağlamına aynı liste yazılır; betiğin tohumunu
/// <see cref="SandikKaliteMaddePostgresTests"/> karşılaştırır.
/// </summary>
internal static class KaliteMaddeTestDestegi
{
    public static readonly (int Id, string Baslik, string Aciklama)[] Tohum =
    [
        (1, "Proje doğrulama ve ürün hazırlığı",
            "Sandığa alınan her ürünün ilgili projeye ait olduğu proje ambalaj listesine göre doğrulandı. Varsa gerekli tadilatlar ambalaj öncesinde tamamlandı."),
        (2, "Malzeme, ambalajlama ve sabitleme",
            "Ambalaj malzemeleri kontrol edildi. Kullanılan kerestelerde kaliteyi etkileyen kusur bulunmadı. Ürünler uygun şekilde ambalajlandı ve sandık içinde sabitlendi."),
        (3, "Fotoğraf ve arşiv",
            "Sandıktaki her ürünün yeterli sayıda ve net fotoğrafı çekildi. Fotoğraflar doğru sandık kaydına veya klasörüne arşivlendi."),
        (4, "Sandık kapatma ve dış kontrol",
            "Sandık uygun şekilde kapatıldı. Dış yüzeyde çıkıntılı çivi, çakılmamış veya gevşek tahta ya da kaliteyi düşüren benzer bir kusur bulunmadı."),
        (5, "Mühür ve ISPM 15 kontrolü",
            "Gerekli sandık mühürleri vuruldu. ISPM 15 işaretlerinin doğru konumda, yeterli sayıda ve okunaklı olduğu kontrol edildi.")
    ];

    /// <summary>Beş tohum tanımı (aktif, sıra = kimlik).</summary>
    public static List<KaliteKontrolMaddeTanimi> Tanimlar() =>
        Tohum.Select(t => new KaliteKontrolMaddeTanimi { Id = t.Id, Baslik = t.Baslik, Aciklama = t.Aciklama, Sira = t.Id, AktifMi = true })
            .ToList();

    /// <summary>Bellek içi UoW'ye beş tohum tanımını yazar.</summary>
    public static void TanimlariEkle(OrtakMemoryUow uow) => uow.Repo<KaliteKontrolMaddeTanimi>().Rows.AddRange(Tanimlar());

    /// <summary>
    /// İzole PostgreSQL bağlamına beş tohum tanımını açık kimlikle yazar ve kimlik dizisini ileri alır (betik gibi);
    /// uygulamanın eklediği tanım 6'dan başlar.
    /// </summary>
    public static async Task TanimlariEkleAsync(AppDbContext db)
    {
        db.KaliteKontrolMaddeTanimlari.AddRange(Tanimlar());
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            """SELECT setval(pg_get_serial_sequence('"KaliteKontrolMaddeTanimlari"', 'Id'), 5)""");
        db.ChangeTracker.Clear();
    }

    /// <summary>Tohumdaki başlık (kimlik 1–5).</summary>
    public static string Baslik(int id) => Tohum.Single(t => t.Id == id).Baslik;
}
