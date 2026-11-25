using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri;
using _3K.Application.Features.AmbalajIslemleri.Commands;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Application.Features.AmbalajIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Üretim Planı penceresinden eklenen iç sandık (26.11.2026): Özel Sandıklar iç sandık kaydıdır, eklemek finans kaydı
/// açmaz. Üretim formu oluşunca formdaki üst sandıkların hiç finansa gitmemiş iç sandıkları aynı işlemde aktarılır;
/// form içeriği değişmez, geri alınmış ya da kaynağı bastırılmış iç sandık yeniden aktarılmaz, biri aktarılamıyorsa
/// form oluşmaz ve hiçbir şey değişmez.
/// </summary>
public sealed class AmbalajPlanIcSandikFormTests
{
    private const int UstSandikId = 115;
    private const int DigerUstSandikId = 116;
    private static readonly DateTime FormFinansTarihi = new(2026, 10, 15);

    [Fact]
    public async Task IcSandikEkleme_UstSandikNumarasiylaSiralanir_FinansKaydiAcmaz_PlandaListelenir()
    {
        var o = await Ortam.HazirAsync();

        var ilk = await o.IcEkleAsync(UstSandikId, sablonId: 1, adet: 3);
        var ikinci = await o.IcEkleAsync(UstSandikId, sablonId: 2, adet: 1);

        Assert.True(ilk.IsSuccess, ilk.Error?.Message);
        Assert.True(ikinci.IsSuccess, ikinci.Error?.Message);
        Assert.Equal(("15.1", 3, 1), (ilk.Value!.SandikNo, ilk.Value.Adet, ilk.Value.IcSandikSablonId));
        Assert.Equal(("15.2", 1, 2), (ikinci.Value!.SandikNo, ikinci.Value.Adet, ikinci.Value.IcSandikSablonId));
        Assert.All(o.IcSandiklar, k => Assert.False(k.UretimeAlindi));
        Assert.Empty(o.Uow.Repo<FinansIsKaydi>().Rows);
        Assert.All(o.Finans.Cagrilar.SelectMany(c => c), m => Assert.False(m.KaynakAktif));

        var plan = await o.PlanAsync();
        Assert.True(plan.IsSuccess, plan.Error?.Message);
        Assert.Equal(["15.1", "15.2"], plan.Value!.IcSandiklar!.Select(x => x.SandikNo));
        Assert.All(plan.Value.IcSandiklar!, x => Assert.Equal((3, UstSandikId, "15"), (x.Tur, x.UstKaynakSandikId!.Value, x.UstSandikNo!)));
        // Plan kalemi ve form seçimi değildir.
        Assert.DoesNotContain(plan.Value.Kalemler, k => o.IcSandiklar.Any(ic => ic.Id == k.Id));
    }

    [Fact]
    public async Task Form_UstSandigiSecilenIcSandiklariAktarir_SecilmeyeniBirakir_FormIcerigiDegismez()
    {
        var o = await Ortam.HazirAsync();
        var a = (await o.IcEkleAsync(UstSandikId, 1, 3)).Value!.Id;
        var b = (await o.IcEkleAsync(UstSandikId, 2, 1)).Value!.Id;
        var digeri = (await o.IcEkleAsync(DigerUstSandikId, 1, 2)).Value!.Id;
        var ust = o.Plan(UstSandikId);

        var sonuc = await o.FormAsync([ust.Id]);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        foreach (var ic in new[] { o.Kayit(a), o.Kayit(b) })
        {
            Assert.True(ic.UretimeAlindi);
            Assert.Equal(AmbalajUretimDurumu.Uretimde, ic.UretimDurumu);
            Assert.NotNull(ic.UretimTarihi);
            Assert.Equal(FormFinansTarihi, ic.FinansTarihi);
            Assert.Contains(o.Hareketler, h => h.AmbalajUretimKaydiId == ic.Id &&
                h.Islem == AmbalajOzelSandikFinansCommandHandler.AktarimIslemi &&
                h.Aciklama == AmbalajFormOlusturCommandHandler.IcSandikAktarimAciklamasi);
        }
        var diger = o.Kayit(digeri);
        Assert.False(diger.UretimeAlindi);
        Assert.Equal(AmbalajUretimDurumu.Planlandi, diger.UretimDurumu);
        Assert.DoesNotContain(o.Hareketler, h => h.AmbalajUretimKaydiId == digeri &&
            h.Islem == AmbalajOzelSandikFinansCommandHandler.AktarimIslemi);

        // Form kaydı ve içeriği yalnız seçilen üst sandıktır (S6).
        Assert.Equal([ust.Id], o.Uow.Repo<AmbalajUretimFormuSurumu>().Rows.Single().Kayitlar.Select(x => x.AmbalajUretimKaydiId));
        Assert.Single(sonuc.Value!.Form.Kalemler);
        Assert.Equal("15", sonuc.Value.Form.Kalemler[0].SandikNo);

        // Finans tek pakette üst sandık ve iç sandıkları kaynak anahtarıyla, iç sandık iş türü ve tipiyle alır.
        var paket = o.Finans.Cagrilar.Last();
        Assert.Equal(3, paket.Count);
        Assert.All(paket, m => Assert.True(m.KaynakAktif));
        var icModeller = paket.Where(m => m.IsTuru == FinansIsTuru.IcSandik).ToList();
        Assert.Equal(
            new[] { (o.Kayit(a).IsAkisKimligi.ToString("D"), 3m, (int?)1), (o.Kayit(b).IsAkisKimligi.ToString("D"), 1m, (int?)2) },
            icModeller.Select(m => (m.KaynakKayitId, m.Adet, m.IcSandikSablonId)));
        Assert.All(icModeller, m => Assert.Equal(FormFinansTarihi, m.FinansTarihi));
        Assert.DoesNotContain(paket, m => m.KaynakKayitId == diger.IsAkisKimligi.ToString("D"));

        // Pencere iç sandığın durumunu plan yanıtından okur.
        var plan = (await o.PlanAsync()).Value!;
        Assert.Equal(new[] { true, true, false },
            plan.IcSandiklar!.OrderBy(x => x.Id).Select(x => x.UretimeAlindi));
    }

    [Fact]
    public async Task Form_AyniIslemKimligiTekrari_IcSandigiIkinciKezIslemez()
    {
        var o = await Ortam.HazirAsync();
        var ic = (await o.IcEkleAsync(UstSandikId, 1, 3)).Value!.Id;
        var anahtar = Guid.NewGuid();
        var ilk = await o.FormAsync([o.Plan(UstSandikId).Id], anahtar: anahtar);
        Assert.True(ilk.IsSuccess, ilk.Error?.Message);
        var uretimTarihi = o.Kayit(ic).UretimTarihi;
        var sayilar = o.Sayilar();

        var tekrar = await o.FormAsync([o.Plan(UstSandikId).Id], anahtar: anahtar);

        Assert.True(tekrar.IsSuccess, tekrar.Error?.Message);
        Assert.Equal(ilk.Value!.Id, tekrar.Value!.Id);
        Assert.Equal(uretimTarihi, o.Kayit(ic).UretimTarihi);
        Assert.Equal(sayilar, o.Sayilar());
    }

    /// <summary>
    /// Gerçek sıra: form iç sandığı aktarır → Özel Sandıklar'dan geri alınır → sandığa yeni iç sandık eklenir → form
    /// yeniden oluşturulur. Yeni iç sandık gider (S3), geri alınmış iç sandık otomatik yeniden aktarılmaz (S2).
    /// </summary>
    [Fact]
    public async Task YenidenOlusturma_SonradanEkleneniAktarir_GeriAlinmisiAtlar()
    {
        var o = await Ortam.HazirAsync();
        var geriAlinan = (await o.IcEkleAsync(UstSandikId, 1, 3)).Value!.Id;
        Assert.True((await o.FormAsync([o.Plan(UstSandikId).Id])).IsSuccess);
        Assert.True(o.Kayit(geriAlinan).UretimeAlindi);
        var geriAl = await o.OzelFinansAsync(geriAlinan, aktar: false);
        Assert.True(geriAl.IsSuccess, geriAl.Error?.Message);
        Assert.False(o.Kayit(geriAlinan).UretimeAlindi);
        var sonradan = (await o.IcEkleAsync(UstSandikId, 2, 1)).Value!.Id;
        Assert.Equal("15.2", o.Kayit(sonradan).SandikNo);

        var yeniden = await o.FormAsync([o.Plan(UstSandikId).Id], yenidenOlustur: true);

        Assert.True(yeniden.IsSuccess, yeniden.Error?.Message);
        Assert.Equal(2, yeniden.Value!.Surum);
        Assert.True(o.Kayit(sonradan).UretimeAlindi);
        Assert.False(o.Kayit(geriAlinan).UretimeAlindi);
        Assert.Equal(AmbalajUretimDurumu.Planlandi, o.Kayit(geriAlinan).UretimDurumu);
        var paket = o.Finans.Cagrilar.Last();
        Assert.Contains(paket, m => m.KaynakKayitId == o.Kayit(sonradan).IsAkisKimligi.ToString("D") && m.KaynakAktif);
        Assert.DoesNotContain(paket, m => m.KaynakKayitId == o.Kayit(geriAlinan).IsAkisKimligi.ToString("D"));

        // Geri alınmış iç sandık Özel Sandıklar'dan elle yeniden aktarılabilir.
        Assert.True((await o.OzelFinansAsync(geriAlinan, aktar: true)).IsSuccess);
        Assert.True(o.Kayit(geriAlinan).UretimeAlindi);
    }

    /// <summary>Finans'ta kalıcı silinip kaynağı bastırılmış iç sandık formla aktarılmaz ve üretime alınmış sayılmaz.</summary>
    [Fact]
    public async Task BastirilmisKaynak_FormlaAktarilmaz()
    {
        var o = await Ortam.HazirAsync();
        var ic = (await o.IcEkleAsync(UstSandikId, 1, 3)).Value!.Id;
        o.Uow.Repo<FinansKaynakBastirma>().Rows.Add(new FinansKaynakBastirma
        {
            Id = 1, KaynakTuru = FinansKaynakTurleri.AmbalajUretim, KaynakKayitId = o.Kayit(ic).IsAkisKimligi.ToString("D"),
            Aciklama = "Kalıcı silindi"
        });

        var sonuc = await o.FormAsync([o.Plan(UstSandikId).Id]);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.False(o.Kayit(ic).UretimeAlindi);
        Assert.Equal(AmbalajUretimDurumu.Planlandi, o.Kayit(ic).UretimDurumu);
        Assert.DoesNotContain(o.Finans.Cagrilar.Last(), m => m.IsTuru == FinansIsTuru.IcSandik);
    }

    [Theory]
    [InlineData(0, 800)]
    [InlineData(3, 0)]
    public async Task EksikAdetVeyaOlculuIcSandik_Form409_HicbirSeyDegismez(int adet, decimal boy)
    {
        var o = await Ortam.HazirAsync();
        var ic = o.Kayit((await o.IcEkleAsync(UstSandikId, 1, 3)).Value!.Id);
        // Kayıt sonradan bozulmuş olabilir (eski veri); aktarım kuralı form anında yeniden denetlenir.
        ic.Adet = adet;
        ic.Boy = boy;
        var ust = o.Plan(UstSandikId);
        var ustOncesi = AmbalajUretimYardimcilari.Snapshot(ust);
        var icOncesi = AmbalajUretimYardimcilari.Snapshot(ic);
        var sayilar = o.Sayilar();

        var sonuc = await o.FormAsync([ust.Id]);

        Assert.Equal(409, sonuc.StatusCode);
        Assert.Equal("15.1 numaralı iç sandığın adedi veya ölçüleri eksik olduğu için üretim formu oluşturulamadı.",
            sonuc.Error!.Message);
        Assert.Equal(ustOncesi, AmbalajUretimYardimcilari.Snapshot(ust));
        Assert.Equal(icOncesi, AmbalajUretimYardimcilari.Snapshot(ic));
        Assert.Equal(sayilar, o.Sayilar());
    }

    [Fact]
    public async Task FormdaIcSandikKimligi_Hala409_IcSandikDegismez()
    {
        var o = await Ortam.HazirAsync();
        var ic = o.Kayit((await o.IcEkleAsync(UstSandikId, 1, 3)).Value!.Id);
        var oncesi = AmbalajUretimYardimcilari.Snapshot(ic);
        var sayilar = o.Sayilar();

        var sonuc = await o.FormAsync([o.Plan(UstSandikId).Id, ic.Id]);

        Assert.Equal(409, sonuc.StatusCode);
        Assert.StartsWith("Özel sandık için üretim formu oluşturulmaz", sonuc.Error!.Message);
        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(ic));
        Assert.Equal(sayilar, o.Sayilar());
    }

    /// <summary>
    /// Üst kayıt kimliği başka projedeki bir iç sandıkta formun kaydına işaret etse bile (bozuk/eski veri) form o
    /// projenin kaydını değiştirmez, finansa göndermez.
    /// </summary>
    [Fact]
    public async Task Form_BaskaProjedekiIcSandigiAktarmaz()
    {
        var o = await Ortam.HazirAsync();
        var ust = o.Plan(UstSandikId);
        o.Uow.Repo<Proje>().Rows.Add(new Proje { Id = 20, ProjeNo = "PB-20", Musteri = "Diğer", ProjeTipiId = (int)ProjeTipi.Normal });
        var yabanci = new AmbalajUretimKaydi
        {
            IsAkisKimligi = Guid.NewGuid(), ProjeId = 20, BagimsizKayitMi = true, Tur = AmbalajSandikTuru.Ic, UstKayitId = ust.Id,
            KaynakModul = AmbalajKaynakModulu.Manuel, SandikNo = "15.1", Ad = "İç A", SandikCinsi = AmbalajSandikCinsi.IcKatlanir,
            IcSandikSablonId = 1, Adet = 2, Boy = 800, En = 400, Yukseklik = 350, AmbalajaDahil = true, TalimatVeren = "Usta"
        };
        await o.Uow.Repo<AmbalajUretimKaydi>().AddAsync(yabanci);
        var oncesi = AmbalajUretimYardimcilari.Snapshot(yabanci);

        var sonuc = await o.FormAsync([ust.Id]);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(yabanci));
        Assert.DoesNotContain(o.Hareketler, h => h.AmbalajUretimKaydiId == yabanci.Id);
        Assert.DoesNotContain(o.Finans.Cagrilar.SelectMany(c => c), m => m.KaynakKayitId == yabanci.IsAkisKimligi.ToString("D"));
        Assert.DoesNotContain(o.Uow.Repo<FinansIsKaydi>().Rows, f => f.KaynakKayitId == yabanci.IsAkisKimligi.ToString("D"));
    }

    /// <summary>
    /// İç sandığın üst kaydı dış kolinin bu projedeki plan kaydıdır; aynı kaynak sandığa işaret eden başka projedeki
    /// kayıt ya da Özel Sandıklar kaydı üst seçilmez.
    /// </summary>
    [Fact]
    public async Task IcSandikKaydi_UstKaydiBaskaProjedenVeOzelKayittanSecmez()
    {
        var o = await Ortam.HazirAsync();
        var rows = o.Uow.Repo<AmbalajUretimKaydi>().Rows;
        // Listenin başına konur: süzgeç olmasa ilk eşleşen bunlar olurdu.
        rows.Insert(0, new AmbalajUretimKaydi
        {
            Id = 900, IsAkisKimligi = Guid.NewGuid(), ProjeId = 20, KaynakKayitId = UstSandikId, SandikNo = "99",
            Tur = AmbalajSandikTuru.Normal, AmbalajaDahil = true
        });
        rows.Insert(0, new AmbalajUretimKaydi
        {
            Id = 901, IsAkisKimligi = Guid.NewGuid(), ProjeId = 10, KaynakKayitId = UstSandikId, SandikNo = "ILV-001",
            BagimsizKayitMi = true, Tur = AmbalajSandikTuru.Ilave, AmbalajaDahil = true
        });

        var sonuc = await o.IcEkleAsync(UstSandikId, 1, 2);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal("15.1", sonuc.Value!.SandikNo);
        Assert.Equal(o.Plan(UstSandikId).Id, o.Kayit(sonuc.Value.Id).UstKayitId);
    }

    /// <summary>
    /// Var olan davranış korunur: dış koli Özel Sandıklar'da İlave'ye dönüştürülmüşse (plan kaydı kalmaz) iç sandık o
    /// İlave kaydına bağlanır ve numarasını ondan alır; başka projedeki kayıt yine seçilmez.
    /// </summary>
    [Fact]
    public async Task IcSandikKaydi_PlanKaydiYoksaAyniProjedekiIlaveKaydinaBaglanir()
    {
        var o = await Ortam.HazirAsync();
        var plan = o.Plan(UstSandikId);
        plan.BagimsizKayitMi = true;
        plan.Tur = AmbalajSandikTuru.Ilave;
        plan.SandikNo = "ILV-001";
        o.Uow.Repo<AmbalajUretimKaydi>().Rows.Insert(0, new AmbalajUretimKaydi
        {
            Id = 900, IsAkisKimligi = Guid.NewGuid(), ProjeId = 20, KaynakKayitId = UstSandikId, SandikNo = "99",
            Tur = AmbalajSandikTuru.Normal, AmbalajaDahil = true
        });

        var sonuc = await o.IcEkleAsync(UstSandikId, 1, 2);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal("ILV-001.1", sonuc.Value!.SandikNo);
        Assert.Equal(plan.Id, o.Kayit(sonuc.Value.Id).UstKayitId);
    }

    /// <summary>
    /// Kaynak sandığa bağlı kayıt İç'e çevrilmişse formla aktarılmaz: kaynaklı kayda müdahale Özel Sandıklar'da kaynak
    /// müdahalesi kapısıyla yapılır.
    /// </summary>
    [Fact]
    public async Task KaynakliIcKayit_FormlaAktarilmaz()
    {
        var o = await Ortam.HazirAsync();
        var ic = o.Kayit((await o.IcEkleAsync(UstSandikId, 1, 2)).Value!.Id);
        ic.KaynakKayitId = 117;
        ic.KaynakModul = AmbalajKaynakModulu.Sandik;
        var oncesi = AmbalajUretimYardimcilari.Snapshot(ic);

        var sonuc = await o.FormAsync([o.Plan(UstSandikId).Id]);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(ic));
        Assert.DoesNotContain(o.Finans.Cagrilar.Last(), m => m.KaynakKayitId == ic.IsAkisKimligi.ToString("D"));
    }

    /// <summary>
    /// Plan kaydetme ve ambalaj kararı yanıtları plan sorgusuyla aynı durum görünürlüğünü uygular: Üretimde görme izni
    /// olmayan rol o durumdaki kalemi ve iç sandığı yanıtta almaz; tüm izinli rolde ikisi de gelir.
    /// </summary>
    [Fact]
    public async Task PlanKaydetVeKarar_DurumIzniOlmayanaUretimdekiKalemVeIcSandikGelmez()
    {
        var o = await Ortam.HazirAsync();
        var uretimdeIc = (await o.IcEkleAsync(UstSandikId, 1, 2)).Value!.Id;
        var bekleyenIc = (await o.IcEkleAsync(DigerUstSandikId, 1, 1)).Value!.Id;
        Assert.True((await o.FormAsync([o.Plan(UstSandikId).Id])).IsSuccess);
        Assert.Equal(AmbalajUretimDurumu.Uretimde, o.Kayit(uretimdeIc).UretimDurumu);
        var secili = new[] { UstSandikId, DigerUstSandikId }.Where(id => o.Plan(id).UretimeAlindi).ToList();
        var kisitli = OrtakRoller.Haric(_3K.Core.Constants.YetkiKodlari.Ambalaj.UretimdeGoruntule);

        foreach (var (roller, gorunur) in new[] { (kisitli, false), (o.Roller, true) })
        {
            var plan = await o.PlanKaydetAsync(roller, secili);
            var karar = await o.KarariKaydetAsync(roller, DigerUstSandikId, o.Plan(DigerUstSandikId).AmbalajaDahil);
            foreach (var yanit in new[] { plan, karar })
            {
                Assert.True(yanit.IsSuccess, yanit.Error?.Message);
                Assert.Equal(gorunur, yanit.Value!.Kalemler.Any(k => k.KaynakSandikId == UstSandikId));
                Assert.Equal(gorunur, yanit.Value.IcSandiklar!.Any(x => x.Id == uretimdeIc));
                Assert.Contains(yanit.Value.IcSandiklar!, x => x.Id == bekleyenIc);
                Assert.Contains(yanit.Value.Kalemler, k => k.KaynakSandikId == DigerUstSandikId);
            }
        }
    }

    [Fact]
    public async Task PlanSorgusu_OlcuVeM3IzniOlmayanaIcSandikOlcusuGitmez()
    {
        var o = await Ortam.HazirAsync();
        Assert.True((await o.IcEkleAsync(UstSandikId, 1, 2)).IsSuccess);

        var tum = (await o.PlanAsync()).Value!;
        var kisitli = (await o.PlanAsync(OrtakRoller.Haric(
            _3K.Core.Constants.YetkiKodlari.Ambalaj.OlcuGoruntule, _3K.Core.Constants.YetkiKodlari.Ambalaj.M3Goruntule))).Value!;

        Assert.Equal((800m, 400m, 350m), (Assert.Single(tum.IcSandiklar!).Boy, tum.IcSandiklar![0].En, tum.IcSandiklar[0].Yukseklik));
        var ic = Assert.Single(kisitli.IcSandiklar!);
        Assert.Null(ic.Boy);
        Assert.Null(ic.En);
        Assert.Null(ic.Yukseklik);
        Assert.Null(ic.HacimM3);
        Assert.Equal(("15.1", 2), (ic.SandikNo, ic.Adet));
    }

    private sealed class Ortam
    {
        private Ortam()
        {
            Uow.Repo<Proje>().Rows.Add(new Proje { Id = 10, ProjeNo = "PA-10", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal });
            foreach (var (id, no) in new[] { (UstSandikId, "15"), (DigerUstSandikId, "16") })
                Uow.Repo<Sandik>().Rows.Add(new Sandik
                {
                    Id = id, ProjeId = 10, SandikNo = no, Ad = "Radyatör", TipId = (int)SandikTipi.AhsapKapali,
                    Boy = 1400, En = 1000, Yukseklik = 1375, NetKg = 260, GrossKg = 410, CreatedDate = new DateTime(2026, 10, 1)
                });
            Uow.Repo<AmbalajIcSandikSablonu>().Rows.AddRange(
                new AmbalajIcSandikSablonu { Id = 1, Ad = "İç A", SandikCinsi = AmbalajSandikCinsi.IcKatlanir, Boy = 800, En = 400, Yukseklik = 350 },
                new AmbalajIcSandikSablonu { Id = 2, Ad = "İç B", SandikCinsi = AmbalajSandikCinsi.IcKatlanir, Boy = 500, En = 500, Yukseklik = 500 });
            Finans = new FinansKaydedici(Uow);
        }

        public OrtakMemoryUow Uow { get; } = new();
        public OrtakUser User { get; } = new();
        public OrtakRoller Roller { get; } = OrtakRoller.TumIzinler();
        public FinansKaydedici Finans { get; }
        public List<AmbalajUretimHareketi> Hareketler => Uow.Repo<AmbalajUretimHareketi>().Rows;
        public List<AmbalajUretimKaydi> IcSandiklar => Uow.Repo<AmbalajUretimKaydi>().Rows
            .Where(k => k.BagimsizKayitMi && k.Tur == AmbalajSandikTuru.Ic).ToList();

        /// <summary>Kaynak senkronuyla 15 ve 16 numaralı sandıkların plan kayıtları oluşmuş proje.</summary>
        public static async Task<Ortam> HazirAsync()
        {
            var ortam = new Ortam();
            var senkron = await ortam.Senkronizasyon().SenkronizeEtAsync(10, ortam.User, default);
            Assert.True(senkron.IsSuccess, senkron.Error?.Message);
            Assert.True(ortam.Plan(UstSandikId).AmbalajaDahil);
            return ortam;
        }

        public AmbalajUretimKaydi Plan(int sandikId) =>
            Uow.Repo<AmbalajUretimKaydi>().Rows.Single(k => k.KaynakKayitId == sandikId && !k.BagimsizKayitMi && k.ProjeId == 10);

        public AmbalajUretimKaydi Kayit(int id) => Uow.Repo<AmbalajUretimKaydi>().Rows.Single(k => k.Id == id);

        private AmbalajKaynakSenkronizasyonService Senkronizasyon() => new(Uow, Finans);

        /// <summary>Pencerenin gönderdiği gövde: Özel Sandıklar iç sandık eklemesiyle aynıdır (tür 3, şablondan).</summary>
        public Task<Result<AmbalajBagimsizSandikDto>> IcEkleAsync(int ustSandikId, int sablonId, int adet)
        {
            var sablon = Uow.Repo<AmbalajIcSandikSablonu>().Rows.Single(s => s.Id == sablonId);
            return new AmbalajBagimsizSandikKaydetCommandHandler(Uow, User, Roller, Senkronizasyon(), Finans,
                    new AmbalajKritikIslemDenetimi(Uow, Roller, User))
                .Handle(new AmbalajBagimsizSandikKaydetCommand
                {
                    ProjeId = 10, Tur = 3, UstKaynakSandikId = ustSandikId, IcSandikSablonId = sablonId, Ad = sablon.Ad,
                    SandikTipi = IcSandikKatlanirKurali.SandikTipiAdi, Adet = adet, Boy = sablon.Boy, En = sablon.En,
                    Yukseklik = sablon.Yukseklik, TalimatVeren = "Usta"
                }, default);
        }

        public Task<Result<AmbalajFormSurumuDto>> FormAsync(List<int> kayitIdleri, bool yenidenOlustur = false, Guid? anahtar = null) =>
            new AmbalajFormOlusturCommandHandler(Uow, User, Roller, Finans).Handle(new AmbalajFormOlusturCommand
            {
                ProjeId = 10, KayitIdleri = kayitIdleri, YenidenOlustur = yenidenOlustur, FinansTarihi = FormFinansTarihi,
                IdempotencyAnahtari = anahtar ?? Guid.NewGuid()
            }, default);

        public Task<Result<AmbalajBagimsizSandikDto>> OzelFinansAsync(int id, bool aktar) =>
            new AmbalajOzelSandikFinansCommandHandler(Uow, User, Roller, Finans, new AmbalajKritikIslemDenetimi(Uow, Roller, User))
                .Handle(new AmbalajOzelSandikFinansCommand { SandikId = id, Aktar = aktar }, default);

        public Task<Result<AmbalajPlanlamaPlanDto>> PlanAsync(IRolService? roller = null) =>
            new GetAmbalajPlanlamaPlanQueryHandler(Uow, roller ?? Roller, User).Handle(new GetAmbalajPlanlamaPlanQuery { ProjeId = 10 }, default);

        public Task<Result<AmbalajPlanlamaPlanDto>> PlanKaydetAsync(IRolService roller, IReadOnlyList<int> seciliKaynakSandikIds) =>
            new AmbalajPlanKaydetCommandHandler(Uow, User, roller, Senkronizasyon(), Finans, new AmbalajKritikIslemDenetimi(Uow, roller, User))
                .Handle(new AmbalajPlanKaydetCommand { ProjeId = 10, Grup = 1, SeciliKaynakSandikIds = seciliKaynakSandikIds }, default);

        public Task<Result<AmbalajPlanlamaPlanDto>> KarariKaydetAsync(IRolService roller, int sandikId, bool dahil) =>
            new AmbalajKarariKaydetCommandHandler(Uow, User, roller, Senkronizasyon(), Finans, new AmbalajKritikIslemDenetimi(Uow, roller, User))
                .Handle(new AmbalajKarariKaydetCommand { SandikId = sandikId, AmbalajaDahilMi = dahil }, default);

        public (int Kaydetme, int Hareket, int Form, int FinansCagrisi) Sayilar() =>
            (Uow.SaveCount, Hareketler.Count, Uow.Repo<AmbalajUretimFormuSurumu>().Rows.Count, Finans.Cagrilar.Count);
    }

    /// <summary>
    /// Aktarım paketlerini kaydeder ve gerçek servis gibi aktif kaynak için kaynak anahtarlı iş kaydı açar (geri alınan
    /// kaynağın iş kaydı pasif kalır, silinmez); bastırılmış kaynakta kayıt açmaz.
    /// </summary>
    private sealed class FinansKaydedici(OrtakMemoryUow uow) : IFinansUretimAktarimService
    {
        public List<IReadOnlyList<FinansUretimAktarimModel>> Cagrilar { get; } = [];

        public Task<FinansSenkronizasyonSonucModel> UretimKayitlariniAktarAsync(
            IReadOnlyList<FinansUretimAktarimModel> modeller,
            CancellationToken cancellationToken)
        {
            Cagrilar.Add(modeller);
            var isler = uow.Repo<FinansIsKaydi>();
            foreach (var model in modeller)
            {
                var tur = model.KaynakTuru.ToUpperInvariant();
                var mevcut = isler.Rows.FirstOrDefault(x => x.KaynakTuru == tur && x.KaynakKayitId == model.KaynakKayitId &&
                                                            x.KaynakBileseni == model.KaynakBileseni);
                if (mevcut != null) { mevcut.KaynakAktif = model.KaynakAktif; continue; }
                if (!model.KaynakAktif || uow.Repo<FinansKaynakBastirma>().Rows.Any(x => x.KaynakKayitId == model.KaynakKayitId))
                    continue;
                isler.Rows.Add(new FinansIsKaydi
                {
                    Id = isler.Rows.Count + 1, KaynakTuru = tur, KaynakKayitId = model.KaynakKayitId,
                    KaynakBileseni = model.KaynakBileseni, KaynakAktif = true, IsTuru = model.IsTuru
                });
            }
            return Task.FromResult(new FinansSenkronizasyonSonucModel(0, modeller.Count, 0));
        }
    }
}
