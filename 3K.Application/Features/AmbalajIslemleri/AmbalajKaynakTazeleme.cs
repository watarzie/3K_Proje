using _3K.Application.Features.AmbalajIslemleri.Commands;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri;

/// <summary>
/// Ambalaj kaydını güncel kaynak sandıktan açık bir kullanıcı işlemiyle tazelemenin ortak adımları. Üretim formu
/// oluşturma (tamamlanmamış kayıtlar) ve tamamlanan ölçüleri sandıktan güncelleme (A8, tamamlanmış kayıtlar) aynı
/// eşleme, ölçü denetimi, PO geçmişi denetimi ve alan kuralını (<see cref="AmbalajKaynakSenkronizasyonService"/>)
/// kullanır; arka plan senkronu kilitli/ilerlemiş kaydı ezmez, bu adımlar yalnız açık işlemde çalışır.
/// </summary>
internal static class AmbalajKaynakTazeleme
{
    /// <summary>Tazelenecek kayıt, güncel kaynak sandığı ve projesi.</summary>
    internal sealed record Eslesme(AmbalajUretimKaydi Kayit, Sandik Sandik, Proje Proje);

    /// <summary>
    /// Adayları kaynak sandıklarıyla eşler. Kaynağı silinmiş ya da başka projeye taşınmış sandığın kaydı eşleşmez ve
    /// bilinen son değerleriyle kalır.
    /// </summary>
    public static List<Eslesme> Eslestir(IUnitOfWork uow, IReadOnlyCollection<AmbalajUretimKaydi> adaylar)
    {
        adaylar = adaylar.Where(k => k.KaynakKayitId.HasValue && k.ProjeId.HasValue).ToList();
        if (adaylar.Count == 0) return [];
        var sandikIdleri = adaylar.Select(k => k.KaynakKayitId!.Value).Distinct().ToList();
        var sandiklar = uow.GetRepository<Sandik>().Queryable().Where(s => sandikIdleri.Contains(s.Id)).ToDictionary(s => s.Id);
        var projeIdleri = adaylar.Select(k => k.ProjeId!.Value).Distinct().ToList();
        var projeler = uow.GetRepository<Proje>().Queryable().Where(p => projeIdleri.Contains(p.Id)).ToDictionary(p => p.Id);
        return adaylar
            .Where(k => projeler.ContainsKey(k.ProjeId!.Value) &&
                        sandiklar.TryGetValue(k.KaynakKayitId!.Value, out var kaynakSandik) && kaynakSandik.ProjeId == k.ProjeId)
            .Select(k => new Eslesme(k, sandiklar[k.KaynakKayitId!.Value], projeler[k.ProjeId!.Value]))
            .ToList();
    }

    /// <summary>Kaynakta ölçüsü (veya sandık adedi) eksik sandıkların numaraları.</summary>
    public static List<string> OlcusuEksikSandiklar(IEnumerable<Eslesme> eslesmeler) =>
        eslesmeler.Where(x =>
            {
                var kaynak = AmbalajUretimPolitikasi.KaynakDegerleri(x.Sandik);
                return !AmbalajUretimYardimcilari.OlculerGecerli(true, kaynak.Cins,
                    AmbalajUretimYardimcilari.SandikAdediHesapla(x.Sandik.SandikNo), kaynak.Boy, kaynak.En, kaynak.Yukseklik);
            })
            .Select(x => x.Sandik.SandikNo).ToList();

    /// <summary>
    /// Kaynak sandık kaydın finansa giden değerlerini (ad, cins, ölçü, numara, adet) değiştiriyor mu? Değişmeyen kayıt
    /// tazelenmez; böylece yalnız formül sürümü farkı tamamlanmış üretimin m³'ünü sessizce değiştirmez.
    /// </summary>
    public static bool KaynakDegerleriniDegistirirMi(Eslesme eslesme) =>
        AmbalajUretimPolitikasi.KaynakFiyatEslesmesiniDegistirirMi(eslesme.Kayit, eslesme.Sandik) ||
        !string.Equals(eslesme.Kayit.SandikNo, eslesme.Sandik.SandikNo, StringComparison.Ordinal) ||
        eslesme.Kayit.Adet != AmbalajUretimYardimcilari.SandikAdediHesapla(eslesme.Sandik.SandikNo);

    /// <summary>
    /// Finans kalemi (NET/SARF bileşenlerinden herhangi biri) iptal edilmiş PO dahil PO geçmişi olan kayıtların sandık
    /// numaraları. Finans servisi bu kalemde fiyat eşleşmesi değişikliğini reddeder; kullanıcıya hiçbir kayıt
    /// değiştirilmeden, sandık numarasıyla söylenir.
    /// </summary>
    public static List<string> PoGecmisliSandiklar(IUnitOfWork uow, IReadOnlyCollection<AmbalajUretimKaydi> kayitlar)
    {
        var poGecmisliAkislar = AmbalajKritikIslemDenetimi.PoBaglari(uow, kayitlar);
        return kayitlar.Where(k => poGecmisliAkislar.ContainsKey(k.IsAkisKimligi.ToString("D"))).Select(k => k.SandikNo).ToList();
    }

    /// <summary>
    /// Finans kalemi (NET/SARF bileşenlerinden herhangi biri) Finans'ta elle miktarlı (<see cref="FinansIsKaydi.FinansMiktariManuel"/>)
    /// ya da elle hacimli (<see cref="FinansIsKaydi.HacimManuel"/>) olan kayıtların sandık numaraları. Finans aktarımı bu
    /// kalemlerde elle girilen miktarı/hacmi korur; yeni ölçünün m³'ü Finans'a yansımaz ve kullanıcıya ayrıca söylenir.
    /// </summary>
    public static List<string> FinanstaElleMiktarliSandiklar(IUnitOfWork uow, IReadOnlyCollection<AmbalajUretimKaydi> kayitlar)
    {
        if (kayitlar.Count == 0) return [];
        var akisIdleri = kayitlar.Select(k => k.IsAkisKimligi.ToString("D")).ToList();
        var elleAkislar = uow.GetRepository<FinansIsKaydi>().Queryable()
            .Where(f => f.KaynakTuru.ToUpper() == FinansKaynakTurleri.AmbalajUretim &&
                        akisIdleri.Contains(f.KaynakKayitId!) && (f.FinansMiktariManuel || f.HacimManuel))
            .Select(f => f.KaynakKayitId!)
            .ToHashSet();
        return kayitlar.Where(k => elleAkislar.Contains(k.IsAkisKimligi.ToString("D"))).Select(k => k.SandikNo).ToList();
    }

    /// <summary>
    /// Eşleşen kayıtları kaynaktan tazeler; değişen kaydı günceller ve alan hareketini yazar, değişmeyende son
    /// senkronizasyon tarihi dahil hiçbir şey yazılmaz. Değişen kayıtları döndürür; kaydetmek çağıranın işidir.
    /// </summary>
    public static async Task<List<AmbalajUretimKaydi>> UygulaAsync(
        IUnitOfWork uow,
        IEnumerable<Eslesme> eslesmeler,
        string islem,
        int kullaniciId,
        string? aciklama = null)
    {
        var repo = uow.GetRepository<AmbalajUretimKaydi>();
        var tazelenenler = new List<AmbalajUretimKaydi>();
        foreach (var (kayit, sandik, proje) in eslesmeler)
        {
            var eski = AmbalajUretimYardimcilari.Snapshot(kayit);
            var eskiSenkronizasyonTarihi = kayit.KaynakSonSenkronizasyonTarihi;
            AmbalajKaynakSenkronizasyonService.FormIcinKaynaktanTazele(kayit, proje, sandik);
            var degismedi = AmbalajUretimYardimcilari.Snapshot(kayit)
                .Where(x => x.Key != nameof(AmbalajUretimKaydi.KaynakSonSenkronizasyonTarihi))
                .All(x => eski.TryGetValue(x.Key, out var eskiDeger) && eskiDeger == x.Value);
            if (degismedi)
            {
                // Değişiklik yoksa kayıt ve geçmiş yazılmaz; son senkronizasyon tarihi de yerinde kalır.
                kayit.KaynakSonSenkronizasyonTarihi = eskiSenkronizasyonTarihi;
                continue;
            }
            repo.Update(kayit);
            await AmbalajUretimYardimcilari.AlanHareketleriniEkleAsync(uow, kayit, eski, islem, kullaniciId, aciklama);
            tazelenenler.Add(kayit);
        }
        return tazelenenler;
    }
}
