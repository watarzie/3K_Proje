using System.Globalization;
using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;

namespace _3K.Infrastructure.Services;

/// <summary>
/// Proje müdürü = sistem kullanıcısı (Madde 2, Y-19). Eşleşme kuralını kurar, projeye elle atar ve seçenekleri okur.
/// <para>
/// <b>Bellekte eşleşme.</b> Kullanıcı sayısı küçüktür (rol başına birkaç kişi); <c>AdSoyad</c> anahtarı Türkçe karakter ve
/// Unicode normalleştirmesi gerektirdiği için SQL'e çevrilmez, kullanıcılar bir kez okunup anahtar bellekte hesaplanır
/// (<see cref="ProjeMuduruEslesmeKurali"/>). Aday araması da aynı nedenle bellektedir ve en fazla
/// <see cref="ProjeMuduruKurali.AdayEnFazla"/> satır döner.
/// </para>
/// <para>
/// <b>Elle atama.</b> Proje bağı, hatırlanan yazılış (ekle/güncelle/sil) ve hareket kayıtları tek veritabanı
/// transaction'ında yazılır. Proje bağı koşullu yazılır (<c>WHERE Id = @id AND ProjeMuduruKullaniciId IS NOT DISTINCT FROM
/// @eski</c>; <c>Projeler</c>'de satır sürümü yoktur): arada başka bir istek müdürü değiştirdiyse 0 satır güncellenir ve
/// 409 döner, hiçbir şey yazılmaz (ikinci hareketin eski değeri yanlış olamaz). Aynı yazılışı aynı anda iki atama yazarsa
/// benzersiz anahtar ya da yazılışın xmin'i ikincisini durdurur (409). Koşullu güncelleme yalnız müdür alanını ve güncelleme
/// izini (<c>UpdatedDate</c>/<c>UpdatedBy</c>) yazar: sevk kilidinin (<c>ProjectLockInterceptor</c>) müdür istisnasıyla
/// aynı alan kümesidir, sevk edilmiş projede de çalışır (L-03).
/// </para>
/// </summary>
internal sealed class ProjeMuduruService(AppDbContext context, IUnitOfWork unitOfWork) : IProjeMuduruService
{
    private const string YazilisAnahtarIndeksi = "IX_ProjeMuduruYazilislari_AdAnahtari";

    /// <summary>Atama arada başka bir istekle değiştiğinde (409).</summary>
    internal const string EszamanliAtamaMesaji = "Proje müdürü siz atarken başka bir işlemle değişti; tekrar deneyin.";

    private static readonly CultureInfo Turkce = CultureInfo.GetCultureInfo("tr-TR");

    public async Task<ProjeMuduruEslesmeKurali> EslesmeKuraliAsync(CancellationToken cancellationToken = default)
    {
        var yazilislar = await context.ProjeMuduruYazilislari.AsNoTracking()
            .Select(y => new { y.AdAnahtari, y.KullaniciId })
            .ToListAsync(cancellationToken);
        var kullanicilar = await context.Kullanicilar.AsNoTracking()
            .Select(k => new ProjeMuduruKullanicisi(k.Id, k.AdSoyad))
            .ToListAsync(cancellationToken);
        return new ProjeMuduruEslesmeKurali(
            yazilislar.Select(y => new KeyValuePair<string, int>(y.AdAnahtari, y.KullaniciId)),
            kullanicilar);
    }

    public async Task<ProjeMuduruAtamaSonucu> ProjeyeAtaAsync(
        int projeId, int? kullaniciId, int aktorKullaniciId, CancellationToken cancellationToken)
    {
        // Proje izlenmez: bağ aşağıda koşullu güncellemeyle yazılır (izlenen kopya ayrıca kaydedilmesin).
        var proje = await context.Projeler.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projeId, cancellationToken)
                    ?? throw new KayitBulunamadiException(ProjeMuduruKurali.ProjeBulunamadiMesaji);

        string? yeniAdSoyad = null;
        if (kullaniciId is int hedef)
        {
            yeniAdSoyad = await AdSoyadAsync(hedef, cancellationToken)
                          ?? throw new KayitBulunamadiException(ProjeMuduruKurali.KullaniciBulunamadiMesaji);
        }

        var eskiKullaniciId = proje.ProjeMuduruKullaniciId;
        var eskiAdSoyad = eskiKullaniciId is int eski ? await AdSoyadAsync(eski, cancellationToken) : null;

        // Çekideki ham ad (iz) yazılışın anahtarıdır; ham adı olmayan projede hatırlanacak yazılış yoktur.
        var anahtar = ProjeMuduruAdKurali.Anahtar(proje.ProjeMuduru);
        var yazilis = anahtar is null
            ? null
            : await context.ProjeMuduruYazilislari.SingleOrDefaultAsync(y => y.AdAnahtari == anahtar, cancellationToken);

        var yazilisHatirlandi = false;
        HareketGecmisi? yazilisHareketi = null;
        if (kullaniciId is int atanan && anahtar is not null)
        {
            // Atamada yazılış atanan kullanıcıya bağlanır (yoksa eklenir, başkasını gösteriyorsa düzeltilir): sonraki
            // çekilerde aynı yazılış doğrudan bu kullanıcıyla eşleşir.
            var gorunenAd = ProjeMuduruAdKurali.GorunenAd(proje.ProjeMuduru)!;
            if (yazilis is null)
            {
                context.ProjeMuduruYazilislari.Add(new ProjeMuduruYazilisi
                {
                    AdAnahtari = anahtar,
                    Ad = gorunenAd,
                    KullaniciId = atanan
                });
            }
            else if (yazilis.KullaniciId != atanan || yazilis.Ad != gorunenAd)
            {
                if (yazilis.KullaniciId != atanan)
                {
                    // Yazılış başka kullanıcıdan alınıyor: sonraki çekilerin eşleşmesini değiştirdiği için ayrı iz bırakır.
                    var oncekiAdSoyad = await AdSoyadAsync(yazilis.KullaniciId, cancellationToken);
                    yazilisHareketi = ProjeMuduruHareketi.YazilisTasindi(proje, gorunenAd, yazilis.KullaniciId,
                        oncekiAdSoyad, atanan, yeniAdSoyad!, aktorKullaniciId);
                }
                yazilis.KullaniciId = atanan;
                yazilis.Ad = gorunenAd;
            }

            yazilisHatirlandi = true;
        }
        else if (kullaniciId is null && yazilis is not null && eskiKullaniciId is int kaldirilan &&
                 yazilis.KullaniciId == kaldirilan)
        {
            // Kaldırma bu yazılışın o kullanıcıyı göstermediğini söyler: hatırlanan eşleşme silinir, sonraki çeki adı
            // yeniden AdSoyad kuralıyla değerlendirilir.
            context.ProjeMuduruYazilislari.Remove(yazilis);
        }

        var bagDegisti = eskiKullaniciId != kullaniciId;
        if (bagDegisti)
        {
            context.HareketGecmisleri.Add(kullaniciId is int yeni
                ? ProjeMuduruHareketi.Atandi(proje, yeni, yeniAdSoyad!, eskiAdSoyad, aktorKullaniciId, "elle")
                : ProjeMuduruHareketi.Kaldirildi(proje, eskiAdSoyad, aktorKullaniciId));
        }

        if (yazilisHareketi is not null)
            context.HareketGecmisleri.Add(yazilisHareketi);

        if (bagDegisti || context.ChangeTracker.HasChanges())
        {
            await YazAsync(async ct =>
            {
                if (bagDegisti)
                {
                    var guncellenen = await context.Projeler
                        .Where(p => p.Id == projeId && p.ProjeMuduruKullaniciId == eskiKullaniciId)
                        .ExecuteUpdateAsync(set => set
                            .SetProperty(p => p.ProjeMuduruKullaniciId, kullaniciId)
                            .SetProperty(p => p.UpdatedDate, (DateTime?)TurkeyTime.Now)
                            .SetProperty(p => p.UpdatedBy, aktorKullaniciId.ToString(CultureInfo.InvariantCulture)), ct);
                    if (guncellenen != 1)
                        throw IsKuraliException.Cakisma(EszamanliAtamaMesaji);
                }
                await KaydetAsync(ct);
                return true;
            }, cancellationToken);
        }

        return new ProjeMuduruAtamaSonucu
        {
            ProjeId = proje.Id,
            KullaniciId = kullaniciId,
            KullaniciAdSoyad = yeniAdSoyad,
            YazilisHatirlandi = yazilisHatirlandi
        };
    }

    public async Task<IReadOnlyList<ProjeMuduruSecenegi>> SecenekleriAsync(
        int? projeTipiId, bool? isSevkEdilen, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
    {
        // Proje listesiyle aynı tip/sevk/görünürlük ifadesi: seçenekte görünen her müdür süzülen listede en az bir proje bulur.
        var gorunenProjeler = ProjeRepository.ListeSuzgeci(
            context.Projeler.AsNoTracking(), projeTipiId, isSevkEdilen, kapsam);
        return await context.Kullanicilar.AsNoTracking()
            .Where(k => gorunenProjeler.Any(p => p.ProjeMuduruKullaniciId == k.Id))
            .OrderBy(k => k.AdSoyad).ThenBy(k => k.Id)
            .Select(k => new ProjeMuduruSecenegi { Id = k.Id, AdSoyad = k.AdSoyad })
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProjeMuduruAdayi>> AdaylariAsync(string? arama, CancellationToken cancellationToken)
    {
        var kullanicilar = await context.Kullanicilar.AsNoTracking()
            .Select(k => new ProjeMuduruAdayi { Id = k.Id, AdSoyad = k.AdSoyad, RolAdi = k.Rol.Ad })
            .ToListAsync(cancellationToken);

        IEnumerable<ProjeMuduruAdayi> suzulen = kullanicilar;
        var metin = arama?.Trim();
        if (!string.IsNullOrEmpty(metin))
        {
            // Arama eşleme anahtarında yapılır ("mudur" "Müdür"ü bulur); anahtarı olmayan metin (yalnız rakam, işaret) adı
            // soyadında düz metin olarak aranır.
            var aranan = ProjeMuduruAdKurali.Anahtar(metin);
            suzulen = aranan is not null
                ? kullanicilar.Where(k => ProjeMuduruAdKurali.Anahtar(k.AdSoyad)?.Contains(aranan, StringComparison.Ordinal) == true)
                : kullanicilar.Where(k => k.AdSoyad.Contains(metin, StringComparison.OrdinalIgnoreCase));
        }

        return suzulen
            .OrderBy(k => k.AdSoyad, StringComparer.Create(Turkce, ignoreCase: true))
            .ThenBy(k => k.Id)
            .Take(ProjeMuduruKurali.AdayEnFazla)
            .ToList();
    }

    private Task<string?> AdSoyadAsync(int kullaniciId, CancellationToken cancellationToken) =>
        context.Kullanicilar.AsNoTracking().Where(k => k.Id == kullaniciId).Select(k => (string?)k.AdSoyad)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Yazma adımlarını tek transaction'da çalıştırır. Eşzamanlı istek aynı proje satırını yazarsa Serializable transaction
    /// serileştirme hatası verir; UnitOfWork bunu eşzamanlılık çakışmasına çevirir, burada sözleşmedeki 409 olur.
    /// </summary>
    private async Task YazAsync(Func<CancellationToken, Task<bool>> islem, CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(islem, cancellationToken);
        }
        catch (ConcurrencyConflictException cakisma)
        {
            throw IsKuraliException.Cakisma(EszamanliAtamaMesaji, cakisma);
        }
    }

    private async Task KaydetAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ihlal) when (ihlal.ConstraintName == YazilisAnahtarIndeksi)
        {
            // Aynı yazılışı aynı anda başka bir atama ekledi; ön okumayı ikisi de boş gördü, benzersiz indeks ikincisini durdurur.
            throw IsKuraliException.Cakisma(EszamanliAtamaMesaji, ihlal);
        }
        catch (ConcurrencyConflictException cakisma)
        {
            throw IsKuraliException.Cakisma(EszamanliAtamaMesaji, cakisma);
        }
    }
}
