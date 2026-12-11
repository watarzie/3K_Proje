using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace _3K.Infrastructure.Services.Finans;

/// <summary>
/// Satır yuvarlama farkını (<see cref="FinansIsKaydi.SatirYuvarlamaFarki"/>) yeniden yazar. Satırı etkileyen her Finans
/// yazması, kendi değişikliğinden önceki ve sonraki satır anahtarlarıyla bunu aynı transaction içinde çağırır; satırların
/// bütün kayıtları tek sorguda yüklenir ve serbest kayıtların farkı <see cref="FinansSatirYuvarlamasi.Hesapla"/> ile
/// yazılır. Donuk kayıt (aktif PO, elle net, PO öncesi onaylı ya da onay bekleyen) değişmez; güvenlik sınırını aşan satıra
/// dokunulmaz ve uyarı yazılır. Servisler birbirini çağırmadığı için ortak adım burada durur.
/// </summary>
internal sealed class FinansSatirYuvarlamaYurutucu(
    AppDbContext context,
    FinansDenetimKaydi denetim,
    FinansPoOnayOkuyucu poOnay,
    ILogger<FinansSatirYuvarlamaYurutucu> logger)
{
    /// <summary>Kayıtların şu anki satır anahtarları; kaydı değiştirmeden önce eski satırı hatırlamak için alınır.</summary>
    public static HashSet<FinansSatirAnahtari> Anahtarlar(IEnumerable<FinansIsKaydi> kayitlar)
        => kayitlar.Select(FinansSatirYuvarlamasi.Anahtar).ToHashSet();

    /// <summary>
    /// Bekleyen değişiklikleri kaydeder (yeni kaydın kimliği ve güncel değerler için), verilen satırların ve kayıtların
    /// güncel satırlarının farkını yeniden yazar ve kaydeder. Açık transaction'a katılır; kendisi transaction açmaz.
    /// </summary>
    public async Task YenidenHesaplaAsync(
        IEnumerable<FinansSatirAnahtari> eskiAnahtarlar,
        IEnumerable<FinansIsKaydi> kayitlar,
        CancellationToken cancellationToken)
    {
        await context.SaveChangesAsync(cancellationToken);
        var anahtarlar = eskiAnahtarlar.Concat(kayitlar.Select(FinansSatirYuvarlamasi.Anahtar)).ToHashSet();
        if (anahtarlar.Count == 0)
            return;

        var satirKayitlari = (await AdaySorgu(anahtarlar).ToListAsync(cancellationToken))
            .Where(x => anahtarlar.Contains(FinansSatirYuvarlamasi.Anahtar(x)))
            .ToList();
        var onayBekleyen = await poOnay.OnayBekleyenKalemlerAsync(satirKayitlari, cancellationToken);
        var sonuc = FinansSatirYuvarlamasi.Hesapla(satirKayitlari, x => onayBekleyen.Contains(x.Id));

        foreach (var atlanan in sonuc.Atlananlar)
        {
            logger.LogWarning(
                "Finans satır yuvarlaması atlandı: fark {Fark} güvenlik sınırı {Sinir} üstünde. Proje {ProjeId} {ProjeNo}, " +
                "iş türü {IsTuru}, dönem {Donem:yyyy-MM}, birim fiyat {BirimFiyat}, kayıt sayısı {KayitSayisi}",
                atlanan.Fark, atlanan.Sinir, atlanan.Anahtar.ProjeId, atlanan.Anahtar.ProjeNo, atlanan.Anahtar.IsTuru,
                atlanan.Anahtar.Donem, atlanan.Anahtar.BirimFiyat, atlanan.KayitSayisi);
        }

        var degisti = false;
        foreach (var (kayit, fark) in sonuc.Farklar)
        {
            if (kayit.SatirYuvarlamaFarki == fark)
                continue;
            denetim.DegisiklikEkle(nameof(FinansIsKaydi), kayit.Id, nameof(FinansIsKaydi.SatirYuvarlamaFarki),
                kayit.SatirYuvarlamaFarki, fark);
            kayit.SatirYuvarlamaFarki = fark;
            degisti = true;
        }

        if (degisti)
            await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Bütün satırların kayıtlarını kapsayan tek sorgu: Özel İş kayıtları kimlikle, diğerleri iş türü × ay aralığı ×
    /// (proje ya da elle proje no) kümeleriyle. Kümelerin çapraz çarpımı fazladan kayıt getirebilir; çağıran tam anahtarla
    /// süzer. İzlenir: fark aynı bağlamda yazılır. Donuk kayıt ayrımı için aktif PO bilgisi yüklenir.
    /// </summary>
    private IQueryable<FinansIsKaydi> AdaySorgu(IReadOnlyCollection<FinansSatirAnahtari> anahtarlar)
    {
        var ozelIds = anahtarlar.Where(x => x.OzelIsId.HasValue).Select(x => x.OzelIsId!.Value).Distinct().ToArray();
        var satirlar = anahtarlar.Where(x => !x.OzelIsId.HasValue).ToList();
        var turler = satirlar.Select(x => x.IsTuru).Distinct().ToArray();
        var projeIds = satirlar.Where(x => x.ProjeId.HasValue).Select(x => x.ProjeId!.Value).Distinct().ToArray();
        var elleProjeNolari = satirlar.Where(x => !x.ProjeId.HasValue).Select(x => x.ProjeNo).Distinct().ToArray();
        var baslangic = satirlar.Count == 0 ? DateTime.MinValue : satirlar.Min(x => x.Donem);
        var bitis = satirlar.Count == 0 ? DateTime.MinValue : satirlar.Max(x => x.Donem).AddMonths(1);

        return context.Set<FinansIsKaydi>()
            .Include(x => x.SiparisKalemleri)
                .ThenInclude(x => x.FinansSiparis)
            .AsSplitQuery()
            .Where(x => ozelIds.Contains(x.Id) ||
                        (x.IsTuru != FinansIsTuru.OzelIs && turler.Contains(x.IsTuru) &&
                         x.FinansDonemi >= baslangic && x.FinansDonemi < bitis &&
                         ((x.ProjeId.HasValue && projeIds.Contains(x.ProjeId.Value)) ||
                          (!x.ProjeId.HasValue && elleProjeNolari.Contains(x.ProjeNo)))));
    }
}
