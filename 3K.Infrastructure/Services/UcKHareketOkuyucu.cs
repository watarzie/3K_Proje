using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services;

/// <summary>
/// 3K Sahası hareket okumaları: canlı ve arşiv tabloları aynı süzgeçle okunur, iki projeksiyon UNION ALL ile birleştirilir.
/// Karşılama tanımı (<see cref="UcKHareketTuru.Karsilama"/>): çeki satırının 3K durum hareketi (işlem tipi 5) ve yeni
/// değeri bir karşılama durumu (<see cref="UcKSahaKurali.KarsilamaDurumlari"/>); eski değer şartı yoktur (aynı durumun
/// tekrar karşılanması da karşılamadır). Proje bilgisi hareketin çeki satırından tamamlanır: hareketin proje alanı istek
/// gövdesinden yazıldığı için tek başına güvenilmez; satır yoksa (silinmiş) hareketin projesi kullanılır. Durum
/// değiştirmez.
/// </summary>
internal sealed class UcKHareketOkuyucu(AppDbContext context) : IUcKHareketOkuyucu
{
    /// <summary>Personel özetinde "Karşılanan" ekini okumak için açıklamanın yalnız sonu taşınır (ek en sondadır).</summary>
    private const int KuyrukUzunlugu = 48;

    private static readonly string[] KarsilamaDegerleri =
        [.. UcKSahaKurali.KarsilamaDurumlari.Select(d => d.ToString(CultureInfo.InvariantCulture))];

    private static readonly Expression<Func<HareketGecmisi, bool>> CanliKarsilama = h =>
        h.IslemTipiId == (int)IslemTipi.UcKDurumGuncellendi &&
        h.ReferansTipi == UcKHareketSabitleri.CekiSatiriReferansi &&
        h.YeniDeger != null && KarsilamaDegerleri.Contains(h.YeniDeger);

    private static readonly Expression<Func<HareketGecmisiArsiv, bool>> ArsivKarsilama = h =>
        h.IslemTipiId == (int)IslemTipi.UcKDurumGuncellendi &&
        h.ReferansTipi == UcKHareketSabitleri.CekiSatiriReferansi &&
        h.YeniDeger != null && KarsilamaDegerleri.Contains(h.YeniDeger);

    private static readonly Expression<Func<HareketGecmisi, bool>> CanliToplu = h =>
        h.IslemTipiId == (int)IslemTipi.TopluDurumGuncellendi && h.ReferansTipi == UcKHareketSabitleri.TopluReferansi;

    private static readonly Expression<Func<HareketGecmisiArsiv, bool>> ArsivToplu = h =>
        h.IslemTipiId == (int)IslemTipi.TopluDurumGuncellendi && h.ReferansTipi == UcKHareketSabitleri.TopluReferansi;

    public async Task<UcKHareketSayfasi> KarsilamaHareketleriAsync(
        UcKHareketFiltresi filtre, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filtre);
        var baslangic = filtre.BaslangicDahil;
        var bitis = filtre.BitisHaric;

        var canliTaban = TureGore(
            context.HareketGecmisleri.AsNoTracking().Where(h => h.Tarih >= baslangic && h.Tarih < bitis),
            filtre.Turler, CanliKarsilama, CanliToplu);
        var arsivTaban = TureGore(
            context.HareketGecmisleriArsiv.AsNoTracking().Where(h => h.Tarih >= baslangic && h.Tarih < bitis),
            filtre.Turler, ArsivKarsilama, ArsivToplu);
        var satirlar = context.CekiSatirlari.AsNoTracking();

        // İki projeksiyon aynı biçimde olmalıdır ki UNION ALL çevrilsin. Satır sol birleştirilir: proje satırdan gelir.
        var birlesik =
            (from h in canliTaban
             join cs in satirlar on h.ReferansId equals cs.Id.ToString() into eslesen
             from cs in eslesen.DefaultIfEmpty()
             select new UcKHareketKaydi
             {
                 Id = h.Id,
                 ArsivdenMi = false,
                 ProjeId = cs != null ? cs.Ceki.ProjeId : h.ProjeId,
                 ProjeNo = cs != null ? cs.Ceki.Proje.ProjeNo : h.Proje.ProjeNo,
                 ReferansTipi = h.ReferansTipi,
                 ReferansId = h.ReferansId,
                 ReferansMetni = h.ReferansMetni,
                 Islem = h.Islem,
                 IslemTipiId = h.IslemTipiId,
                 KullaniciId = h.KullaniciId,
                 KullaniciAdi = h.Kullanici.AdSoyad,
                 Tarih = h.Tarih,
                 EskiDeger = h.EskiDeger,
                 YeniDeger = h.YeniDeger,
                 Aciklama = h.Aciklama
             })
            .Concat(
                from h in arsivTaban
                join cs in satirlar on h.ReferansId equals cs.Id.ToString() into eslesen
                from cs in eslesen.DefaultIfEmpty()
                select new UcKHareketKaydi
                {
                    Id = h.Id,
                    ArsivdenMi = true,
                    ProjeId = cs != null ? cs.Ceki.ProjeId : h.ProjeId,
                    ProjeNo = cs != null ? cs.Ceki.Proje.ProjeNo : h.ProjeNo ?? string.Empty,
                    ReferansTipi = h.ReferansTipi,
                    ReferansId = h.ReferansId,
                    ReferansMetni = h.ReferansMetni,
                    Islem = h.Islem,
                    IslemTipiId = h.IslemTipiId,
                    KullaniciId = h.KullaniciId,
                    KullaniciAdi = h.KullaniciAdi ?? string.Empty,
                    Tarih = h.Tarih,
                    EskiDeger = h.EskiDeger,
                    YeniDeger = h.YeniDeger,
                    Aciklama = h.Aciklama
                });

        if (filtre.ProjeId is > 0)
        {
            var projeId = filtre.ProjeId.Value;
            birlesik = birlesik.Where(x => x.ProjeId == projeId);
        }
        // Y-21: personel özeti ve toplam da görünen projelerin hareketlerinden (proje, proje süzgeciyle aynı alandan).
        if (GridHareketOkuyucu.GorunenProjeIdleri(context, kapsam) is { } gorunenler)
            birlesik = birlesik.Where(x => gorunenler.Contains(x.ProjeId));
        if (!string.IsNullOrWhiteSpace(filtre.Arama))
        {
            var terim = filtre.Arama.Trim().ToLower();
            birlesik = birlesik.Where(x =>
                x.ProjeNo.ToLower().Contains(terim) ||
                (x.ReferansMetni != null && x.ReferansMetni.ToLower().Contains(terim)) ||
                x.KullaniciAdi.ToLower().Contains(terim) ||
                (x.Aciklama != null && x.Aciklama.ToLower().Contains(terim)));
        }

        // Personel özeti personel süzgecinden önce alınır (seçim listesi öteki personeli de göstermeye devam eder). Kullanıcı
        // kimliğine ve açıklamanın sonuna göre gruplanır: "Karşılanan" eki veritabanında sayıya çevrilemediği için aynı
        // sonu taşıyan kayıtlar bir kez okunup bellekte ayrıştırılır; bütün açıklamalar taşınmaz.
        var personelGruplari = await birlesik
            .GroupBy(x => new
            {
                x.KullaniciId,
                Kuyruk = x.Aciklama == null
                    ? null
                    : x.Aciklama.Length > KuyrukUzunlugu ? x.Aciklama.Substring(x.Aciklama.Length - KuyrukUzunlugu, KuyrukUzunlugu) : x.Aciklama
            })
            .Select(g => new { g.Key.KullaniciId, g.Key.Kuyruk, KullaniciAdi = g.Max(x => x.KullaniciAdi), Sayi = g.Count() })
            .ToListAsync(cancellationToken);
        if (filtre.KullaniciId is > 0)
        {
            var kullaniciId = filtre.KullaniciId.Value;
            birlesik = birlesik.Where(x => x.KullaniciId == kullaniciId);
        }

        var sayfa = Math.Max(filtre.SayfaNo, 1);
        var boyut = Math.Max(filtre.SayfaBoyutu, 1);
        var toplam = await birlesik.CountAsync(cancellationToken);
        var kayitlar = await birlesik
            .OrderByDescending(x => x.Tarih)
            .ThenByDescending(x => x.ArsivdenMi)
            .ThenByDescending(x => x.Id)
            .Skip((sayfa - 1) * boyut)
            .Take(boyut)
            .ToListAsync(cancellationToken);

        return new UcKHareketSayfasi
        {
            Kayitlar = kayitlar,
            ToplamKayit = toplam,
            PersonelOzeti = personelGruplari
                .GroupBy(x => x.KullaniciId)
                .Select(g =>
                {
                    var ekli = g
                        .Select(x => (x.Sayi, Miktar: UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir(x.Kuyruk)))
                        .Where(x => x.Miktar.HasValue)
                        .ToList();
                    return new UcKHareketPersonelOzeti(
                        g.Key,
                        g.Max(x => x.KullaniciAdi) ?? string.Empty,
                        g.Sum(x => x.Sayi),
                        ekli.Count == 0 ? null : ekli.Sum(x => x.Sayi * x.Miktar!.Value));
                })
                .OrderByDescending(x => x.KayitSayisi)
                .ThenBy(x => x.KullaniciAdi, StringComparer.CurrentCultureIgnoreCase)
                .ToList()
        };
    }

    public async Task<IReadOnlyDictionary<int, UcKSonKarsilama>> SonKarsilamalariAsync(
        IReadOnlyCollection<int> cekiSatiriIds,
        CancellationToken cancellationToken = default)
    {
        var idMetinleri = cekiSatiriIds.Distinct().Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
        if (idMetinleri.Length == 0)
            return new Dictionary<int, UcKSonKarsilama>();

        var canli = await context.HareketGecmisleri.AsNoTracking()
            .Where(CanliKarsilama)
            .Where(h => h.ReferansId != null && idMetinleri.Contains(h.ReferansId))
            .Select(h => new { h.ReferansId, h.Tarih, h.Id, ArsivdenMi = false, h.KullaniciId, KullaniciAdi = h.Kullanici.AdSoyad })
            .ToListAsync(cancellationToken);
        var arsiv = await context.HareketGecmisleriArsiv.AsNoTracking()
            .Where(ArsivKarsilama)
            .Where(h => h.ReferansId != null && idMetinleri.Contains(h.ReferansId))
            .Select(h => new { h.ReferansId, h.Tarih, h.Id, ArsivdenMi = true, h.KullaniciId, KullaniciAdi = h.KullaniciAdi ?? string.Empty })
            .ToListAsync(cancellationToken);

        // Aynı anda iki kayıt varsa karşılama kayıtları listesindeki sıra (arşiv önce, büyük kimlik önce) uygulanır.
        return canli.Concat(arsiv)
            .GroupBy(x => int.Parse(x.ReferansId!, CultureInfo.InvariantCulture))
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var son = g.OrderByDescending(x => x.Tarih).ThenByDescending(x => x.ArsivdenMi).ThenByDescending(x => x.Id).First();
                    return new UcKSonKarsilama(g.Key, son.Tarih, son.KullaniciId, son.KullaniciAdi);
                });
    }

    public IQueryable<UcKSonKarsilamaTarihi> SonKarsilamaTarihleri() =>
        // ReferansId'de indeks yoktur: satır başına ilişkili alt sorgu yerine karşılamaları bir kez gruplayıp birleştiririz.
        context.HareketGecmisleri.AsNoTracking()
            .Where(CanliKarsilama)
            .Where(h => h.ReferansId != null)
            .Select(h => new { ReferansId = h.ReferansId!, h.Tarih })
            .Concat(context.HareketGecmisleriArsiv.AsNoTracking()
                .Where(ArsivKarsilama)
                .Where(h => h.ReferansId != null)
                .Select(h => new { ReferansId = h.ReferansId!, h.Tarih }))
            .GroupBy(x => x.ReferansId)
            .Select(g => new UcKSonKarsilamaTarihi { ReferansId = g.Key, Tarih = g.Max(x => x.Tarih) });

    public async Task<int> KarsilamaSayisiAsync(
        DateTime baslangicDahil, DateTime bitisHaric, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default)
    {
        var canliSorgu = context.HareketGecmisleri.AsNoTracking().Where(h => h.Tarih >= baslangicDahil && h.Tarih < bitisHaric);
        var arsivSorgu = context.HareketGecmisleriArsiv.AsNoTracking().Where(h => h.Tarih >= baslangicDahil && h.Tarih < bitisHaric);
        // Y-21: sayaç hareketin kendi projesine göre süzülür (karşılama hareketi satırın projesine yazılır).
        if (GridHareketOkuyucu.GorunenProjeIdleri(context, kapsam) is { } gorunenler)
        {
            canliSorgu = canliSorgu.Where(h => gorunenler.Contains(h.ProjeId));
            arsivSorgu = arsivSorgu.Where(h => gorunenler.Contains(h.ProjeId));
        }
        var canli = await canliSorgu.CountAsync(CanliKarsilama, cancellationToken);
        var arsiv = await arsivSorgu.CountAsync(ArsivKarsilama, cancellationToken);
        return canli + arsiv;
    }

    private static IQueryable<T> TureGore<T>(
        IQueryable<T> sorgu,
        UcKHareketTuru turler,
        Expression<Func<T, bool>> karsilama,
        Expression<Func<T, bool>> toplu)
    {
        var karsilamaDahil = turler.HasFlag(UcKHareketTuru.Karsilama);
        var topluDahil = turler.HasFlag(UcKHareketTuru.Toplu);
        if (karsilamaDahil && topluDahil)
        {
            var parametre = karsilama.Parameters[0];
            var ikinci = new ParametreDegistirici(toplu.Parameters[0], parametre).Visit(toplu.Body);
            return sorgu.Where(Expression.Lambda<Func<T, bool>>(Expression.OrElse(karsilama.Body, ikinci), parametre));
        }
        if (topluDahil)
            return sorgu.Where(toplu);
        return sorgu.Where(karsilama);
    }

    private sealed class ParametreDegistirici(ParameterExpression eski, Expression yeni) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == eski ? yeni : base.VisitParameter(node);
    }
}
