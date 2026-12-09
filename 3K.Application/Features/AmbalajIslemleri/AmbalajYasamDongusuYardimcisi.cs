using System.Text.Json;
using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri;

internal static class AmbalajYasamDongusuYardimcisi
{
    /// <summary>
    /// Projenin üretim formu oluşturulmuş aktif ve ambalaja dahil sandıklarından, istenen tür ve bağımsızlık
    /// durumundakilerin formunu güncel veriden yeniden hesaplar (D10: form sürümü tutulmaz; "tüm üretim
    /// formlarını indir" her seferinde güncel veriyi gösterir). Formu olan sandık yoksa null döner.
    /// </summary>
    public static async Task<Result<AmbalajUretimFormuModel>?> GuncelFormAsync(IUnitOfWork uow, int projeId,
        _3K.Core.Enums.AmbalajSandikTuru? tur, bool bagimsizKayitMi, CancellationToken cancellationToken)
    {
        var formluKayitlar = uow.GetRepository<AmbalajUretimFormuKaydi>().Queryable()
            .Select(x => x.AmbalajUretimKaydiId);
        var ids = uow.GetRepository<AmbalajUretimKaydi>().Queryable()
            .Where(k => k.ProjeId == projeId && !k.IptalMi && k.AmbalajaDahil && k.BagimsizKayitMi == bagimsizKayitMi &&
                        (!tur.HasValue || k.Tur == tur) && formluKayitlar.Contains(k.Id))
            .Select(k => k.Id)
            .ToList();
        if (ids.Count == 0) return null;
        return await AmbalajUretimFormuOlusturucu.OlusturAsync(uow, ids, cancellationToken);
    }
    /// <summary>Kayıtlı form sürümünü değişmez önizlemesiyle döndürür; alan maskesi yoktur (sekme R bütün alanları görür).</summary>
    public static AmbalajFormSurumuDto FormDto(AmbalajUretimFormuSurumu entity)
    {
        var form = JsonSerializer.Deserialize<AmbalajUretimFormuModel>(entity.SnapshotJson)!;
        return new(entity.Id, entity.FormKimligi, entity.Surum, entity.CreatedDate, entity.OlusturanKullaniciId, entity.Aciklama, form);
    }

    public static async Task GerceklesmeyiKaydetAsync(IUnitOfWork uow, AmbalajUretimKaydi k, int userId)
    {
        var repo = uow.GetRepository<AmbalajUretimGerceklesmesi>();
        if (repo.Queryable().Any(x => x.AmbalajUretimKaydiId == k.Id)) return;
        var proje = k.ProjeId.HasValue ? await uow.GetRepository<Proje>().GetByIdAsync(k.ProjeId.Value) : null;
        await repo.AddAsync(KayitDegerleriniYaz(new AmbalajUretimGerceklesmesi
        {
            GerceklesmeKimligi = Guid.NewGuid(), Surum = 1, AmbalajUretimKaydiId = k.Id,
            IsAkisKimligi = k.IsAkisKimligi, GerceklesmeTarihi = k.TamamlanmaTarihi ?? TurkeyTime.Now,
            ProjeId = k.ProjeId, ProjeNo = proje?.ProjeNo ?? k.ManuelProjeNo ?? string.Empty,
            ProjeAdi = proje?.Musteri ?? k.ManuelProjeAdi, KullaniciId = userId
        }, k));
    }

    /// <summary>
    /// A8: tamamlanan kaydın ölçüsü sandıktan güncellenince gerçekleşmenin güncel sürümünden kayıttaki yeni sandık
    /// değerleriyle (numara, ad, cins, adet, ölçü, m³, sarf) yeni sürüm yazar; gerçekleşme tarihi ve proje bilgisi
    /// korunur, önceki sürümler değişmez. Gerçekleşmesi hiç olmayan eski tamamlanmış kayıtta ilk sürüm yazılır.
    /// </summary>
    public static async Task GerceklesmeyiOlcudenSurumleAsync(IUnitOfWork uow, AmbalajUretimKaydi k, int userId, string gerekce)
    {
        var repo = uow.GetRepository<AmbalajUretimGerceklesmesi>();
        var guncel = repo.Queryable().Where(x => x.AmbalajUretimKaydiId == k.Id).OrderByDescending(x => x.Surum).FirstOrDefault();
        if (guncel == null)
        {
            await GerceklesmeyiKaydetAsync(uow, k, userId);
            return;
        }
        var yeni = KayitDegerleriniYaz(new AmbalajUretimGerceklesmesi
        {
            GerceklesmeKimligi = guncel.GerceklesmeKimligi, Surum = guncel.Surum + 1, OncekiSurumId = guncel.Id,
            AmbalajUretimKaydiId = k.Id, IsAkisKimligi = guncel.IsAkisKimligi, GerceklesmeTarihi = guncel.GerceklesmeTarihi,
            ProjeId = guncel.ProjeId, ProjeNo = guncel.ProjeNo, ProjeAdi = guncel.ProjeAdi,
            KullaniciId = userId, Gerekce = gerekce
        }, k);
        await repo.AddAsync(yeni);
        // Gerçekleşme düzeltmesiyle aynı iz: eski ve yeni sürümün özetleri kayıt geçmişinde durur.
        await uow.GetRepository<AmbalajUretimHareketi>().AddAsync(new()
        {
            AmbalajUretimKaydiId = k.Id, KullaniciId = userId,
            Islem = "Gerçekleşme ölçüden güncellendi", AlanAdi = "GerceklesmeSnapshot",
            EskiDeger = JsonSerializer.Serialize(new { guncel.Surum, guncel.Adet, guncel.Boy, guncel.En, guncel.Yukseklik, guncel.NetM3, guncel.SarfM3 }),
            YeniDeger = JsonSerializer.Serialize(new { yeni.Surum, yeni.Adet, yeni.Boy, yeni.En, yeni.Yukseklik, yeni.NetM3, yeni.SarfM3 }),
            Aciklama = gerekce
        });
    }

    /// <summary>Gerçekleşmenin kayıttan gelen sandık ve miktar değerleri; ilk sürüm ve ölçü güncellemesi aynı kuralı kullanır.</summary>
    private static AmbalajUretimGerceklesmesi KayitDegerleriniYaz(AmbalajUretimGerceklesmesi g, AmbalajUretimKaydi k)
    {
        var hesaplanir = AmbalajUretimPolitikasi.M3HesaplanabilirMi(k.SandikCinsi);
        g.SandikNo = k.SandikNo;
        g.SandikAdi = k.Ad;
        g.SandikCinsi = k.SandikCinsi;
        g.Tur = k.Tur;
        g.Adet = k.Adet;
        g.Boy = k.Boy;
        g.En = k.En;
        g.Yukseklik = k.Yukseklik;
        g.NetM3 = hesaplanir ? k.M3Override ?? k.HesaplananToplamM3 : null;
        g.SarfM3 = hesaplanir ? k.SarfM3 : null;
        g.FormulVersiyonu = k.M3HesaplamaVersiyonu;
        return g;
    }
}
