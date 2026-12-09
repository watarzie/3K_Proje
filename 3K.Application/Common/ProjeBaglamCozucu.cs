using _3K.Application.Features.CekiIslemleri.Commands;
using System.Globalization;
using System.Text;
using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.HareketGecmisiIslemleri.Queries;
using _3K.Application.Features.OnayIslemleri.Commands;
using _3K.Application.Features.PdfIslemleri.Queries;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.ProjeIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SevkiyatIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Common;

/// <summary>
/// Bir isteğin gövdesinde/rotasında taşıdığı proje bağlamı kimlikleri. İki küme vardır:
/// <list type="bullet">
/// <item>Bağlı kimlikler (<see cref="ProjeId"/> … <see cref="GridSevkKaydiIdleri"/>): <see cref="ProjeId"/> verildiyse
/// bütün kimlikler o projeye ait olmalıdır; gövdedeki proje başka projenin kaydını yetkilendiremez.</item>
/// <item>Ek kimlikler (<c>Ek*</c>, <c>Kok*</c>, <see cref="SahaAktarimIdleri"/>, <c>Onay*</c>): bilerek başka projeye
/// ait olabilen kaynak/hedef kayıtları (projeden karşılama kaynağı, saha hedefi, saha satırının kök kaynağı, onay kaydı).
/// Proje eşleşmesi aranmaz ama görünürlük kapısında her birinin projesi de kapsamda olmalıdır.</item>
/// </list>
/// <see cref="KokCekiSatiriIdleri"/> / <see cref="KokSandikIdleri"/>: saha satırının (ya da saha sandığındaki satırların)
/// <c>KaynakCekiSatiriId</c> ile bağlı olduğu kök kaynak satırın projesi eklenir; kaynağı olmayan satır kök eklemez.
/// <see cref="OnayKomutIdleri"/>: onay kaydının projesine ek olarak saklanan komutun kendi kimlikleri de çözülür (karardan
/// önce). Kapsam dışı modülün onayı (<see cref="ProjeGorunurlukKurali.OnayKapsamDisi"/>) hiçbir proje eklemez.
/// </summary>
public sealed record ProjeKimlikleri(
    int? ProjeId = null,
    IReadOnlyCollection<int>? ProjeIdleri = null,
    IReadOnlyCollection<int>? SandikIdleri = null,
    IReadOnlyCollection<int>? CekiSatiriIdleri = null,
    IReadOnlyCollection<int>? IcerikIdleri = null,
    IReadOnlyCollection<int>? GridSevkKaydiIdleri = null,
    IReadOnlyCollection<int>? EkProjeIdleri = null,
    IReadOnlyCollection<int>? EkSandikIdleri = null,
    IReadOnlyCollection<int>? EkCekiSatiriIdleri = null,
    IReadOnlyCollection<int>? SahaAktarimIdleri = null,
    IReadOnlyCollection<int>? OnayIdleri = null,
    IReadOnlyCollection<int>? KokCekiSatiriIdleri = null,
    IReadOnlyCollection<int>? KokSandikIdleri = null,
    IReadOnlyCollection<int>? OnayKomutIdleri = null);

/// <summary>Kimliklerin çözüldüğü proje: yetki için gerçek tipi, görünürlük için müdür kullanıcısı (ikisi de veritabanından).</summary>
public sealed record ProjeBaglamProjesi(int Id, int ProjeTipiId, int? ProjeMuduruKullaniciId);

/// <summary>
/// Kimlik → proje çözümünün tek yeri. Yetki çözümleyicisi (<see cref="RequestMenuPermissionResolver"/>; proje tipinin
/// izni) ve görünürlük kapısı (<see cref="Behaviors.ProjeGorunurlukBehavior{TRequest,TResponse}"/>; proje müdürü kapsamı,
/// Y-21) aynı çözümü kullanır: olmayan ya da silinmiş kimlik, gövde projesiyle uyuşmayan kayıt ya da sıfır/negatif kimlik
/// çözülemez (kapalı başarısız).
/// <para>
/// İstek kapsamında (scoped) tek örnektir; aynı kimliklerin başarılı çözümü örnekte saklanır, böylece yetki adımı ve kapı
/// aynı isteği iki kez çözmez. Çözülemeyen sonuç saklanmaz (her çağrı yeniden dener; ret yolu zaten kısadır).
/// </para>
/// </summary>
public sealed class ProjeBaglamCozucu(IUnitOfWork unitOfWork, IReadQueryExecutor queryExecutor)
{
    private readonly Dictionary<string, IReadOnlyList<ProjeBaglamProjesi>> _onbellek = new(StringComparer.Ordinal);

    /// <summary>
    /// Görünürlük kapısının kimlikleri: yetki çözümleyicisinin proje bağlamı ve yalnız kapıya özgü bağlamlar (sabit izinli
    /// ama proje kaydına dokunan uçlar, kaynak/hedef proje kimlikleri, onay kaydı). <c>null</c> isteğin kapı dışı olduğunu
    /// söyler (projeler arası liste ya da proje bağımsız uç; sınıflandırma testi her isteği açıkça bir sınıfa koyar).
    /// Bozuk JSON'dan gelen boş koleksiyon yok sayılır; doğrulayıcının 400'ü korunur.
    /// </summary>
    public static ProjeKimlikleri? Kimlikler(object request) => request switch
    {
        // Tam tahsis taşındığında kaynak içerik silinebilir; yetki çözümleyicisi ağ tekrarını aynı kullanıcının hareket
        // kaydından yetkilendirir ve içeriği gövde projesine bağlar. Kapı yalnız gövde projesini ve hedef sandığı arar.
        SandikUrunTasiCommand x => new(x.ProjeId, SandikIdleri: [x.HedefSandikId]),
        // Toplu taşıma: yetki sandıklardan çözülür; kapı gövde projesini de bağlı kümeye koyar (sandıklar ona ait olmalı).
        SandikUrunleriTopluTasiCommand x => new(x.ProjeId, SandikIdleri: [x.KaynakSandikId, x.HedefSandikId]),
        // Projeden karşılama: karşılamanın kaynağı başka projenin satırıdır; kaynak proje de kapsamda olmalıdır.
        UcKDurumGuncelleCommand x => RequestMenuPermissionResolver.ProjeKimlikleriniAl(x)! with
        {
            EkCekiSatiriIdleri = Optional(x.KaynakCekiSatiriId)
        },
        GetProjedenKarsilamaKaynaklariQuery x => new(x.HedefProjeId, EkProjeIdleri: [x.KaynakProjeId]),
        // Saha/yedek malzeme eklemede seçilen kaynak başka normal projenin satırıdır.
        SahaYedekMalzemeEkleCommand x => new(x.ProjeId, SandikIdleri: [x.SandikId], EkCekiSatiriIdleri: Optional(x.CekiSatiriId)),

        // Proje bağı yetki çözümleyicisinde olmayan (sabit izinli) uçlar.
        CekiSatiriAnaVeriGuncelleCommand x => new(CekiSatiriIdleri: [x.CekiSatiriId]),
        CekiSatirlariSilCommand x => new(CekiSatiriIdleri: x.CekiSatiriIds ?? []),
        SandikLokasyonGuncelleCommand x => new(SandikIdleri: x.SandikIds ?? []),
        SandikLokasyonOnayliUygulaCommand x => new(x.ProjeId, SandikIdleri: (x.Kalemler ?? []).Select(k => k.SandikId).ToArray()),
        CekiRevizyonOnayliUygulaCommand x => new(x.ProjeId),
        KaliteDurumGuncelleCommand x => new(x.ProjeId, CekiSatiriIdleri: x.CekiSatiriIdler ?? []),
        SurecDurumGuncelleCommand x => new(x.ProjeId, CekiSatiriIdleri: x.CekiSatiriIdler ?? []),
        GetProjeHareketleriQuery x => new(x.ProjeId),
        GetEksikUrunlerByProjeQuery x => new(x.ProjeId),
        GetProjeDepoSandikPdfQuery x => new(x.ProjeId),
        DashboardProjeSandikDurumQuery x => new(x.ProjeId),
        DashboardProjeSandiklariDrillDownQuery x => new(x.ProjeId),
        GetSahaAktarimlariQuery x => new(x.ProjeId),
        ProjeFotografBaglantisiKaydetCommand x => new(x.ProjeId),
        ProjeFotografBaglantisiSilCommand x => new(x.ProjeId),
        BarkodEtiketProjeQuery x => new(x.ProjeId),
        BarkodEtiketSandiklariQuery x => new(x.ProjeId),
        BarkodEtiketUrunleriQuery x => new(x.ProjeId, SandikIdleri: Optional(x.SandikId)),
        SandikEtiketiOlusturQuery x => new(x.ProjeId),
        UrunEtiketiOlusturQuery x => new(x.ProjeId),
        GetGunlukSandikKaliteDetayiQuery x => new(SandikIdleri: [x.SandikId]),

        // Saha aktarımı ve geri alma: aktarımın kaynak ve hedef projeleri birlikte kapsamda olmalıdır.
        // Geri alma kök kaynak satırı (başka projede) geri yazar; kök projesi de kapsamda olmalıdır.
        SahaAktarimGeriAlCommand x => new(CekiSatiriIdleri: [x.SahaCekiSatiriId], KokCekiSatiriIdleri: [x.SahaCekiSatiriId]),
        SahaAktarimiGeriAlCommand x => new(SahaAktarimIdleri: [x.SahaAktarimId]),
        SahaSandikAktarimlariGeriAlCommand x => new(SandikIdleri: [x.SahaSandikId], KokSandikIdleri: [x.SahaSandikId]),
        OtomatikSahayaAktarCommand x => new(x.ProjeId, EkProjeIdleri: Optional(x.HedefSahaProjeId)),
        OtomatikSahaAktarimOnizleQuery x => new(x.ProjeId, EkProjeIdleri: Optional(x.HedefSahaProjeId)),
        SandiklardanSahaProjesiOlusturCommand x => new(x.KaynakProjeId, SandikIdleri: x.SandikIds ?? [],
            EkProjeIdleri: Optional(x.HedefSahaProjeId)),
        EksiklerdenSahaProjesiOlusturCommand x => EksiklerdenSaha(x),
        SahadanSahayaTasiCommand x => SahadanSahaya(x.KaynakSahaProjeId, x.SahaCekiSatiriIds, x.KaynakSandikId,
            x.HedefSahaProjeId, x.HedefSandikId),
        SahadanSahayaTasimaOnizleQuery x => SahadanSahaya(x.KaynakSahaProjeId, x.SahaCekiSatiriIds, x.KaynakSandikId,
            x.HedefSahaProjeId, x.HedefSandikId),

        // Onay kararı onay kaydının projesine bağlıdır; projesiz kayıt ve kapsam dışı modülün onayı (Finans PO iş onayı)
        // kapıya takılmaz. Onaylama karardan önce saklanan komutun bütün kimliklerini de onaylayanın kapsamında arar;
        // reddetme komutu yürütmediği için yalnız kaydın projesine bakar.
        IslemOnaylaCommand x => new(OnayKomutIdleri: [x.OnayBekleyenIslemId]),
        IslemReddetCommand x => new(OnayIdleri: [x.OnayBekleyenIslemId]),

        // Toplu sevk: gövdedeki her proje kimliği (sandıkların sahibi olmasa da) yanıtta proje numarasıyla döner.
        TopluSevkEtCommand x => RequestMenuPermissionResolver.ProjeKimlikleriniAl(x),

        // Projeler arası listeler kendi sorgu süzgecinden geçer; proje seçiliyse (ProjeId) o proje de kapsamda olmalıdır
        // ki görünmeyen projenin boş listesi ile olmayan projenin boş listesi ayırt edilemesin ve proje kâhini olmasın.
        GetGridIsListesiQuery x => SeciliProje(x.ProjeId),
        GetGridMalKabulGecmisiQuery x => SeciliProje(x.ProjeId),
        GetGridSahaUrunleriQuery x => SeciliProje(x.ProjeId),
        GetUcKIsListesiQuery x => SeciliProje(x.ProjeId),
        GetUcKKarsilamaGecmisiQuery x => SeciliProje(x.ProjeId),
        GetUcKSahaUrunleriQuery x => SeciliProje(x.ProjeId),
        DashboardSahayaAktarilanSandiklarQuery x => SeciliProje(x.ProjeId),
        GunlukSandikTakibiOzetQuery x => SeciliProje(x.ProjeId),
        GunlukSandikTakibiListeQuery x => SeciliProje(x.ProjeId),
        GunlukSandikTakibiRaporQuery x => SeciliProje(x.ProjeId),

        _ => RequestMenuPermissionResolver.ProjeKimlikleriniAl(request)
    };

    /// <summary>
    /// Kimlikleri projelere çözer. Çözülemezse (olmayan/silinmiş kimlik, sıfır/negatif kimlik, gövde projesiyle uyuşmayan
    /// bağlı kayıt) <c>null</c>; hiç kimlik yoksa boş liste döner. Sorgular salt okunurdur.
    /// </summary>
    public async Task<IReadOnlyList<ProjeBaglamProjesi>?> CozAsync(ProjeKimlikleri kimlikler, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kimlikler);
        var anahtar = OnbellekAnahtari(kimlikler);
        if (_onbellek.TryGetValue(anahtar, out var onceki))
            return onceki;
        var sonuc = await CozumleAsync(kimlikler, cancellationToken);
        if (sonuc != null)
            _onbellek[anahtar] = sonuc;
        return sonuc;
    }

    private async Task<IReadOnlyList<ProjeBaglamProjesi>?> CozumleAsync(ProjeKimlikleri kimlikler, CancellationToken cancellationToken)
    {
        var bagli = new HashSet<int>();
        if (kimlikler.ProjeId.HasValue)
        {
            if (kimlikler.ProjeId.Value <= 0) return null;
            bagli.Add(kimlikler.ProjeId.Value);
        }
        if (kimlikler.ProjeIdleri != null)
        {
            if (kimlikler.ProjeIdleri.Any(x => x <= 0)) return null;
            bagli.UnionWith(kimlikler.ProjeIdleri);
        }

        if (!await SandikProjeleriAsync(kimlikler.SandikIdleri, bagli, cancellationToken) ||
            !await SatirProjeleriAsync(kimlikler.CekiSatiriIdleri, bagli, cancellationToken) ||
            !await EkleAsync(kimlikler.IcerikIdleri, from i in unitOfWork.GetRepository<SandikIcerik>().Queryable()
                join s in unitOfWork.GetRepository<Sandik>().Queryable() on i.SandikId equals s.Id
                select new Iliski { Id = i.Id, ProjeId = s.ProjeId }, bagli, cancellationToken) ||
            // Sevk kaydının projesi kayıttaki bağdan; projesi silinmiş kayıt bulunamaz (yetkilendirilemez).
            !await EkleAsync(kimlikler.GridSevkKaydiIdleri, unitOfWork.GetRepository<GridSevkKaydi>().Queryable()
                .Where(k => k.ProjeId != null)
                .Select(k => new Iliski { Id = k.Id, ProjeId = k.ProjeId!.Value }), bagli, cancellationToken))
            return null;

        // Gövde proje kimliği, başka projenin satır/sandığını yetkilendiremez.
        if (kimlikler.ProjeId.HasValue && bagli.Any(x => x != kimlikler.ProjeId.Value))
            return null;

        var tumu = new HashSet<int>(bagli);
        if (kimlikler.EkProjeIdleri != null)
        {
            if (kimlikler.EkProjeIdleri.Any(x => x <= 0)) return null;
            tumu.UnionWith(kimlikler.EkProjeIdleri);
        }
        if (!await SandikProjeleriAsync(kimlikler.EkSandikIdleri, tumu, cancellationToken) ||
            !await SatirProjeleriAsync(kimlikler.EkCekiSatiriIdleri, tumu, cancellationToken) ||
            !await SahaAktarimProjeleriAsync(kimlikler.SahaAktarimIdleri, tumu, cancellationToken) ||
            !await KokSatirProjeleriAsync(kimlikler.KokCekiSatiriIdleri, tumu, cancellationToken) ||
            !await KokSandikProjeleriAsync(kimlikler.KokSandikIdleri, tumu, cancellationToken) ||
            !await OnayProjeleriAsync(kimlikler.OnayIdleri, komutlariDenetle: false, tumu, cancellationToken) ||
            !await OnayProjeleriAsync(kimlikler.OnayKomutIdleri, komutlariDenetle: true, tumu, cancellationToken))
            return null;

        if (tumu.Count == 0)
            return [];
        var idler = tumu.ToArray();
        var projeler = await queryExecutor.ToListAsync(unitOfWork.GetRepository<Proje>().Queryable()
            .Where(x => idler.Contains(x.Id))
            .Select(x => new ProjeBaglamProjesi(x.Id, x.ProjeTipiId, x.ProjeMuduruKullaniciId)), cancellationToken);
        return projeler.Count == idler.Length ? projeler : null;
    }

    private Task<bool> SandikProjeleriAsync(IReadOnlyCollection<int>? idler, HashSet<int> projeler,
        CancellationToken cancellationToken) =>
        EkleAsync(idler, unitOfWork.GetRepository<Sandik>().Queryable()
            .Select(x => new Iliski { Id = x.Id, ProjeId = x.ProjeId }), projeler, cancellationToken);

    private Task<bool> SatirProjeleriAsync(IReadOnlyCollection<int>? idler, HashSet<int> projeler,
        CancellationToken cancellationToken) =>
        EkleAsync(idler, from s in unitOfWork.GetRepository<CekiSatiri>().Queryable()
            join c in unitOfWork.GetRepository<Ceki>().Queryable() on s.CekiId equals c.Id
            select new Iliski { Id = s.Id, ProjeId = c.ProjeId }, projeler, cancellationToken);

    /// <summary>Saha aktarımının saha projesi ve (varsa) kaynak normal/saha projesi.</summary>
    private async Task<bool> SahaAktarimProjeleriAsync(IReadOnlyCollection<int>? idler, HashSet<int> projeler,
        CancellationToken cancellationToken)
    {
        if (idler == null || idler.Count == 0) return true;
        if (idler.Any(x => x <= 0)) return false;
        var tekil = idler.Distinct().ToArray();
        var aktarimlar = await queryExecutor.ToListAsync(unitOfWork.GetRepository<SahaAktarim>().Queryable()
            .Where(x => tekil.Contains(x.Id))
            .Select(x => new { x.SahaProjeId, x.KaynakProjeId, x.KaynakSahaProjeId }), cancellationToken);
        if (aktarimlar.Count != tekil.Length) return false;
        foreach (var aktarim in aktarimlar)
        {
            projeler.Add(aktarim.SahaProjeId);
            if (aktarim.KaynakProjeId is int kaynak) projeler.Add(kaynak);
            if (aktarim.KaynakSahaProjeId is int kaynakSaha) projeler.Add(kaynakSaha);
        }
        return true;
    }

    /// <summary>
    /// Saha satırlarının kök kaynak satırlarının projeleri. Kaynağı olmayan satır kök eklemez; satırın kendisinin varlığı
    /// bağlı kümede ayrıca aranır.
    /// </summary>
    private async Task<bool> KokSatirProjeleriAsync(IReadOnlyCollection<int>? idler, HashSet<int> projeler,
        CancellationToken cancellationToken)
    {
        if (idler == null || idler.Count == 0) return true;
        if (idler.Any(x => x <= 0)) return false;
        var tekil = idler.Distinct().ToArray();
        var kokler = await queryExecutor.ToListAsync(
            (from s in unitOfWork.GetRepository<CekiSatiri>().Queryable()
             join k in unitOfWork.GetRepository<CekiSatiri>().Queryable() on s.KaynakCekiSatiriId equals k.Id
             join c in unitOfWork.GetRepository<Ceki>().Queryable() on k.CekiId equals c.Id
             where tekil.Contains(s.Id)
             select c.ProjeId).Distinct(), cancellationToken);
        projeler.UnionWith(kokler);
        return true;
    }

    /// <summary>Saha sandığındaki satırların kök kaynak satırlarının projeleri (sandık geri alması bunları geri yazar).</summary>
    private async Task<bool> KokSandikProjeleriAsync(IReadOnlyCollection<int>? idler, HashSet<int> projeler,
        CancellationToken cancellationToken)
    {
        if (idler == null || idler.Count == 0) return true;
        if (idler.Any(x => x <= 0)) return false;
        var tekil = idler.Distinct().ToArray();
        var kokler = await queryExecutor.ToListAsync(
            (from i in unitOfWork.GetRepository<SandikIcerik>().Queryable()
             join s in unitOfWork.GetRepository<CekiSatiri>().Queryable() on i.CekiSatiriId equals s.Id
             join k in unitOfWork.GetRepository<CekiSatiri>().Queryable() on s.KaynakCekiSatiriId equals k.Id
             join c in unitOfWork.GetRepository<Ceki>().Queryable() on k.CekiId equals c.Id
             where tekil.Contains(i.SandikId)
             select c.ProjeId).Distinct(), cancellationToken);
        projeler.UnionWith(kokler);
        return true;
    }

    /// <summary>
    /// Onay kaydının projesi; projesiz kayıt projeye eklenmez ama kaydın kendisi var olmalıdır. Kapsam dışı modülün onayı
    /// proje eklemez. <paramref name="komutlariDenetle"/> açıkken saklanan komut onaylı yürütmeyle aynı güvenli çözümle
    /// (<see cref="OnayKomutCozucu"/>) okunur ve kimlikleri de çözülür; okunamayan ya da kimlikleri çözülemeyen komut
    /// kapalı başarısızdır (karar verilmeden ret).
    /// </summary>
    private async Task<bool> OnayProjeleriAsync(IReadOnlyCollection<int>? idler, bool komutlariDenetle, HashSet<int> projeler,
        CancellationToken cancellationToken)
    {
        if (idler == null || idler.Count == 0) return true;
        if (idler.Any(x => x <= 0)) return false;
        var tekil = idler.Distinct().ToArray();
        var onaylar = await queryExecutor.ToListAsync(unitOfWork.GetRepository<OnayBekleyenIslem>().Queryable()
            .Where(x => tekil.Contains(x.Id))
            .Select(x => new { x.ProjeId, x.IslemKodu, x.CommandType, x.PayloadJson }), cancellationToken);
        if (onaylar.Count != tekil.Length) return false;
        foreach (var onay in onaylar)
        {
            if (ProjeGorunurlukKurali.OnayKapsamDisi(onay.IslemKodu))
                continue;
            if (onay.ProjeId is int projeId) projeler.Add(projeId);
            if (!komutlariDenetle)
                continue;

            var komut = OnayKomutCozucu.CozVeyaBos(onay.CommandType, onay.PayloadJson);
            if (komut is null)
                return false;
            // Onaylanabilir komut onay komutu olamaz (IApprovalOperation değildir); özyineleme tek seviyedir.
            if (Kimlikler(komut) is not { } komutKimlikleri)
                continue;
            var komutProjeleri = await CozAsync(komutKimlikleri, cancellationToken);
            if (komutProjeleri is null)
                return false;
            projeler.UnionWith(komutProjeleri.Select(p => p.Id));
        }
        return true;
    }

    private async Task<bool> EkleAsync(IReadOnlyCollection<int>? idler, IQueryable<Iliski> sorgu, HashSet<int> projeler,
        CancellationToken cancellationToken)
    {
        if (idler == null || idler.Count == 0) return true;
        if (idler.Any(x => x <= 0)) return false;
        var tekil = idler.Distinct().ToArray();
        var iliskiler = await queryExecutor.ToListAsync(sorgu.Where(x => tekil.Contains(x.Id)), cancellationToken);
        if (iliskiler.Count != tekil.Length) return false;
        foreach (var iliski in iliskiler) projeler.Add(iliski.ProjeId);
        return true;
    }

    private static ProjeKimlikleri EksiklerdenSaha(EksiklerdenSahaProjesiOlusturCommand x)
    {
        // Kaynak projeler, kaynak satır/sandıklar ve (mevcut sahaya eklemede) hedef saha ve sandıkları; hepsi kapsamda olmalı.
        var sandiklar = (x.Sandiklar ?? []).Where(s => s != null).ToList();
        var urunler = sandiklar.SelectMany(s => s.Urunler ?? []).Where(u => u != null).ToList();
        return new(
            EkProjeIdleri: Optional(x.KaynakProjeId).Concat(Optional(x.HedefSahaProjeId))
                .Concat(urunler.SelectMany(u => Optional(u.KaynakProjeId))).ToArray(),
            EkSandikIdleri: sandiklar.SelectMany(s => Optional(s.HedefSandikId))
                .Concat(urunler.SelectMany(u => Optional(u.KaynakSandikId))).ToArray(),
            EkCekiSatiriIdleri: urunler.Select(u => u.CekiSatiriId).ToArray());
    }

    private static ProjeKimlikleri SahadanSahaya(int kaynakSahaProjeId, IReadOnlyCollection<int>? satirlar, int? kaynakSandikId,
        int hedefSahaProjeId, int? hedefSandikId) =>
        // Kaynak saha bağlı kümededir (satırlar ve kaynak sandık ona ait olmalı); hedef saha ve sandığı ek kümededir.
        // Taşıma satırların kök kaynağını (normal proje) hedef sahaya bağlar; kök projesi de kapsamda olmalıdır.
        new(kaynakSahaProjeId, CekiSatiriIdleri: satirlar ?? [], SandikIdleri: Optional(kaynakSandikId),
            EkProjeIdleri: [hedefSahaProjeId], EkSandikIdleri: Optional(hedefSandikId),
            KokCekiSatiriIdleri: satirlar ?? [], KokSandikIdleri: Optional(kaynakSandikId));

    private static ProjeKimlikleri? SeciliProje(int? projeId) => projeId is > 0 ? new(projeId) : null;

    private static int[] Optional(int? id) => id is > 0 ? [id.Value] : [];

    /// <summary>Kimliklerin yapısal anahtarı: alan sırası sabit, kimlikler sıralı ve tekil.</summary>
    private static string OnbellekAnahtari(ProjeKimlikleri k)
    {
        var sb = new StringBuilder();
        sb.Append(k.ProjeId?.ToString(CultureInfo.InvariantCulture)).Append('|');
        foreach (var liste in new[]
                 {
                     k.ProjeIdleri, k.SandikIdleri, k.CekiSatiriIdleri, k.IcerikIdleri, k.GridSevkKaydiIdleri,
                     k.EkProjeIdleri, k.EkSandikIdleri, k.EkCekiSatiriIdleri, k.SahaAktarimIdleri, k.OnayIdleri,
                     k.KokCekiSatiriIdleri, k.KokSandikIdleri, k.OnayKomutIdleri
                 })
        {
            if (liste != null)
                sb.AppendJoin(',', liste.Distinct().Order().Select(x => x.ToString(CultureInfo.InvariantCulture)));
            sb.Append('|');
        }
        return sb.ToString();
    }

    private sealed class Iliski
    {
        public int Id { get; init; }
        public int ProjeId { get; init; }
    }
}
