using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.Queries
{
    /// <summary>
    /// Grid sahasına gelmiş ve sahada sonuçlanmış (Trafo Sevk, Grid Kapandı) ürünleri veritabanında süzer, sıralar ve sayfalar (Grid'de bekleyen miktar
    /// <see cref="GridSorgulari.GriddeBekleyenIfadesi"/> ile SQL'de hesaplanır). Sevk kilidi dışlaması Grid iş
    /// listesiyle ortaktır; aktif saha aktarımlı normal kök satır düşmez, rozetle işaretlenir. Son mal kabulün tarihi ve
    /// personeli yalnız sayfadaki satırlar için hareket geçmişinden okunur (Grid'e geliş tarihi saklanmaz); son mal
    /// kabule göre sıralama ve tarih süzgeci ise gruplanmış son tarih sol birleştirilerek SQL'de yapılır. Özet,
    /// arama ve süzgeçlerden bağımsızdır. Durum değiştirmez.
    /// </summary>
    public sealed class GetGridSahaUrunleriQueryHandler(
        IUnitOfWork unitOfWork,
        IReadQueryExecutor queryExecutor,
        ILookupCacheService lookupCache,
        ISahaTamamlamaService sahaTamamlamaService,
        IGridHareketOkuyucu hareketOkuyucu,
        IGridSatirSeferOkuyucu seferOkuyucu,
        IProjeGorunurlukService gorunurluk)
        : IRequestHandler<GetGridSahaUrunleriQuery, Result<GridSahaUrunleriDto>>
    {
        public async Task<Result<GridSahaUrunleriDto>> Handle(GetGridSahaUrunleriQuery request, CancellationToken cancellationToken)
        {
            var sayfa = Math.Max(request.PageNumber, 1);
            var sayfaBoyutu = Math.Clamp(request.PageSize, 1, 100);
            var bugun = TurkeyTime.Now.Date;

            // Y-21: liste, toplam ve özet sayılar yalnız görünen projelerden.
            var gorunurKapsam = await gorunurluk.KapsamAsync(cancellationToken);
            var gelmis = queryExecutor.AsNoTracking(
                GridSorgulari.SevkKilidiDisinda(unitOfWork.GetRepository<CekiSatiri>().Queryable())
                    .Gorunenler(gorunurKapsam)
                    .Where(GridSorgulari.GridSahaDurumIfadesi));
            var bekleyenler = gelmis.Where(GridSorgulari.BekleyenPozitifIfadesi);

            var ozetSatirlari = await queryExecutor.ToListAsync(
                bekleyenler.Select(GridSorgulari.BekleyenIle((cs, bekleyen) => new OzetSatiri
                {
                    ProjeId = cs.Ceki.ProjeId,
                    GridDurumuId = cs.GridDurumuId,
                    Bekleyen = bekleyen
                })),
                cancellationToken);
            var bugunMalKabul = await hareketOkuyucu.MalKabulSayisiAsync(bugun, bugun.AddDays(1), gorunurKapsam, cancellationToken);
            var irsaliyesizSayisi = await seferOkuyucu.IrsaliyesizSevkSayisiAsync(gorunurKapsam, cancellationToken);

            var kapsam = GridSahaKapsami.TumuMu(request.Kapsam) ? gelmis
                : GridSahaKapsami.IrsaliyesizMi(request.Kapsam) ? IrsaliyesizKayitli(gelmis)
                : bekleyenler;
            var filtreli = Suz(kapsam, request);
            var tariheGoreSirala = GridSahaSiralama.Normalize(request.Siralama) == GridSahaSiralama.SonMalKabul;
            int toplam;
            IQueryable<CekiSatiri> sayfaSorgusu;
            if (tariheGoreSirala || request.MalKabulBaslangic.HasValue || request.MalKabulBitis.HasValue)
            {
                // Son mal kabul tarihi gerekiyorsa (sıralama ya da süzgeç) hareketlerden gruplanmış tarih sol birleştirilir.
                var tarihli = TariheGoreSuz(MalKabulTarihiyle(filtreli), request);
                toplam = await queryExecutor.CountAsync(tarihli, cancellationToken);
                sayfaSorgusu = tariheGoreSirala
                    ? TariheGoreSirala(tarihli, request.Azalan)
                        .Skip((sayfa - 1) * sayfaBoyutu)
                        .Take(sayfaBoyutu)
                        .Select(x => x.Satir)
                    : Sirala(tarihli.Select(x => x.Satir), request)
                        .Skip((sayfa - 1) * sayfaBoyutu)
                        .Take(sayfaBoyutu);
            }
            else
            {
                toplam = await queryExecutor.CountAsync(filtreli, cancellationToken);
                sayfaSorgusu = Sirala(filtreli, request)
                    .Skip((sayfa - 1) * sayfaBoyutu)
                    .Take(sayfaBoyutu);
            }
            var satirlar = await queryExecutor.ToListAsync(
                sayfaSorgusu
                    .Select(GridSorgulari.BekleyenIle((cs, bekleyen) => new UrunSatiri
                    {
                        Id = cs.Id,
                        ProjeId = cs.Ceki.ProjeId,
                        ProjeNo = cs.Ceki.Proje.ProjeNo,
                        ProjeTipiId = cs.Ceki.Proje.ProjeTipiId,
                        Musteri = cs.Ceki.Proje.Musteri,
                        FiiliSandikNo = cs.FiiliSandikNo,
                        CekideGecenSandikNo = cs.CekideGecenSandikNo,
                        SiraNo = cs.SiraNo,
                        BarkodNo = cs.BarkodNo,
                        OlcuResmiPozNo = cs.OlcuResmiPozNo,
                        Aciklama = cs.Aciklama,
                        BirimId = cs.BirimId,
                        IstenenAdet = cs.IstenenAdet,
                        GridGelenAdet = cs.GridGelenAdet,
                        TrafoSevkAdet = cs.TrafoSevkAdet,
                        GelenMiktar = cs.GelenMiktar,
                        GridDurumuId = cs.GridDurumuId,
                        GridSevkDurumuId = cs.GridSevkDurumuId,
                        GridSevkMiktari = cs.GridSevkMiktari,
                        AktifGridSevkKarsilananMiktari = cs.AktifGridSevkKarsilananMiktari,
                        AktifGridSevkPartisiErkenSonuclandirildiMi = cs.AktifGridSevkPartisiErkenSonuclandirildiMi,
                        UcKDurumuId = cs.UcKDurumuId,
                        KaynakCekiSatiriId = cs.KaynakCekiSatiriId,
                        GridAciklama = cs.GridAciklama,
                        Bekleyen = bekleyen
                    })),
                cancellationToken);

            var sahayaAktarilanlar = await SahayaAktarilanlarAsync(satirlar, cancellationToken);
            var sayfaIdleri = satirlar.Select(x => x.Id).ToList();
            var sonMalKabuller = await hareketOkuyucu.SonMalKabulleriAsync(sayfaIdleri, cancellationToken);
            var irsaliye = await IrsaliyeBilgileriAsync(sayfaIdleri, cancellationToken);

            return Result<GridSahaUrunleriDto>.Success(new GridSahaUrunleriDto
            {
                Ozet = new GridSahaOzetDto
                {
                    BekleyenSatir = ozetSatirlari.Count,
                    BekleyenAdet = ozetSatirlari.Sum(x => x.Bekleyen),
                    ProjeSayisi = ozetSatirlari.Select(x => x.ProjeId).Distinct().Count(),
                    EksikGelenSatir = ozetSatirlari.Count(x => x.GridDurumuId == (int)GridDurum.EksikGeldi),
                    BugunMalKabul = bugunMalKabul,
                    IrsaliyesizSevkSayisi = irsaliyesizSayisi
                },
                Liste = new PaginatedList<GridSahaUrunDto>(
                    satirlar.Select(x => Esle(x, sahayaAktarilanlar.Contains(x.Id), sonMalKabuller.GetValueOrDefault(x.Id), irsaliye)).ToList(),
                    toplam,
                    sayfa,
                    sayfaBoyutu)
            });
        }

        /// <summary>İrsaliyesiz sevk kaydı olan satırlar (GridIrsaliyeKurali.IrsaliyesizKayitIfadesi; SQL alt sorgusu).</summary>
        private IQueryable<CekiSatiri> IrsaliyesizKayitli(IQueryable<CekiSatiri> sorgu)
        {
            var irsaliyesizler = unitOfWork.GetRepository<GridSevkKaydi>().Queryable().Where(GridIrsaliyeKurali.IrsaliyesizKayitIfadesi);
            return sorgu.Where(cs => irsaliyesizler.Any(k => k.CekiSatiriId == cs.Id));
        }

        /// <summary>
        /// Sayfadaki satırların irsaliye bilgisi: girebilir miktar ve engel (irsaliye komutuyla aynı kural ve aynı girdi
        /// okuyucusu), irsaliyesiz miktar ve aktif partinin sefer kayıtları. Yalnız sayfadaki satırlar okunur.
        /// </summary>
        private async Task<IrsaliyeBilgisi> IrsaliyeBilgileriAsync(List<int> idler, CancellationToken cancellationToken)
        {
            if (idler.Count == 0)
                return new IrsaliyeBilgisi(new Dictionary<int, GridIrsaliyeGirebilir>(),
                    new Dictionary<int, IReadOnlyList<GridIrsaliyesizKayit>>(), new Dictionary<int, IReadOnlyList<GridSatirSeferi>>());
            var tamSatirlar = (await unitOfWork.GetRepository<CekiSatiri>().FindAsync(cs => idler.Contains(cs.Id))).ToList();
            var girdiler = await GridIrsaliyeSatirOkuyucu.OkuAsync(unitOfWork, lookupCache, sahaTamamlamaService, tamSatirlar, cancellationToken);
            var girebilirler = tamSatirlar.ToDictionary(
                s => s.Id, s => GridIrsaliyeGirebilirKurali.Hesapla(s, girdiler[s.Id].Bayraklar, girdiler[s.Id].Icerikler));
            return new IrsaliyeBilgisi(
                girebilirler,
                await seferOkuyucu.IrsaliyesizKayitlarAsync(idler, cancellationToken),
                await seferOkuyucu.SatirSeferleriAsync(idler, cancellationToken));
        }

        private static IQueryable<CekiSatiri> Suz(IQueryable<CekiSatiri> sorgu, GetGridSahaUrunleriQuery request)
        {
            if (request.ProjeTipiId is > 0)
            {
                var tip = request.ProjeTipiId.Value;
                sorgu = sorgu.Where(cs => cs.Ceki.Proje.ProjeTipiId == tip);
            }
            if (request.ProjeId is > 0)
            {
                var projeId = request.ProjeId.Value;
                sorgu = sorgu.Where(cs => cs.Ceki.ProjeId == projeId);
            }
            if (request.GridDurumuId is > 0)
            {
                var durum = request.GridDurumuId.Value;
                sorgu = sorgu.Where(cs => cs.GridDurumuId == durum);
            }
            if (!string.IsNullOrWhiteSpace(request.Arama))
            {
                var terim = request.Arama.Trim().ToLower();
                sorgu = sorgu.Where(cs =>
                    cs.Ceki.Proje.ProjeNo.ToLower().Contains(terim) ||
                    cs.Ceki.Proje.Musteri.ToLower().Contains(terim) ||
                    cs.BarkodNo.ToLower().Contains(terim) ||
                    cs.Aciklama.ToLower().Contains(terim) ||
                    (cs.OlcuResmiPozNo != null && cs.OlcuResmiPozNo.ToLower().Contains(terim)) ||
                    (string.IsNullOrWhiteSpace(cs.FiiliSandikNo) ? cs.CekideGecenSandikNo : cs.FiiliSandikNo).ToLower().Contains(terim));
            }
            return sorgu;
        }

        private static IOrderedQueryable<CekiSatiri> Sirala(IQueryable<CekiSatiri> sorgu, GetGridSahaUrunleriQuery request)
        {
            var azalan = request.Azalan;
            IOrderedQueryable<CekiSatiri> sirali = GridSahaSiralama.Normalize(request.Siralama) switch
            {
                GridSahaSiralama.Bekleyen => azalan
                    ? sorgu.OrderByDescending(GridSorgulari.GriddeBekleyenIfadesi)
                    : sorgu.OrderBy(GridSorgulari.GriddeBekleyenIfadesi),
                GridSahaSiralama.Sandik => azalan
                    ? sorgu.OrderByDescending(cs => string.IsNullOrWhiteSpace(cs.FiiliSandikNo) ? cs.CekideGecenSandikNo : cs.FiiliSandikNo)
                    : sorgu.OrderBy(cs => string.IsNullOrWhiteSpace(cs.FiiliSandikNo) ? cs.CekideGecenSandikNo : cs.FiiliSandikNo),
                _ => azalan
                    ? sorgu.OrderByDescending(cs => cs.Ceki.Proje.ProjeNo)
                    : sorgu.OrderBy(cs => cs.Ceki.Proje.ProjeNo)
            };
            return sirali
                .ThenBy(cs => cs.Ceki.Proje.ProjeNo)
                .ThenBy(cs => string.IsNullOrWhiteSpace(cs.FiiliSandikNo) ? cs.CekideGecenSandikNo : cs.FiiliSandikNo)
                .ThenBy(cs => cs.SiraNo)
                .ThenBy(cs => cs.Id);
        }

        /// <summary>Satıra en son mal kabul tarihini ekler (canlı ∪ arşiv); mal kabul kaydı olmayan satırda tarih boştur.</summary>
        private IQueryable<TarihliSatir> MalKabulTarihiyle(IQueryable<CekiSatiri> sorgu) =>
            from cs in sorgu
            join son in hareketOkuyucu.SonMalKabulTarihleri() on cs.Id.ToString() equals son.ReferansId into eslesen
            from son in eslesen.DefaultIfEmpty()
            select new TarihliSatir { Satir = cs, Tarih = son != null ? son.Tarih : null };

        /// <summary>Son mal kabul tarihi aralığı (gün, iki uç dahil); süzgeç verilince tarihi olmayan satır düşer.</summary>
        private static IQueryable<TarihliSatir> TariheGoreSuz(IQueryable<TarihliSatir> sorgu, GetGridSahaUrunleriQuery request)
        {
            if (request.MalKabulBaslangic.HasValue)
            {
                var baslangic = request.MalKabulBaslangic.Value.Date;
                sorgu = sorgu.Where(x => x.Tarih >= baslangic);
            }
            if (request.MalKabulBitis.HasValue)
            {
                var bitisHaric = request.MalKabulBitis.Value.Date.AddDays(1);
                sorgu = sorgu.Where(x => x.Tarih < bitisHaric);
            }
            return sorgu;
        }

        /// <summary>
        /// Son mal kabul tarihine göre sıralar (mal kabul kayıtları sekmesi gibi varsayılan en yeni önce ekranda seçilir);
        /// tarihi olmayan satırlar iki yönde de sondadır, eşitlikte proje, sandık, sıra.
        /// </summary>
        private static IOrderedQueryable<TarihliSatir> TariheGoreSirala(IQueryable<TarihliSatir> sorgu, bool azalan)
        {
            var tarihsizSonda = sorgu.OrderBy(x => x.Tarih == null);
            return (azalan ? tarihsizSonda.ThenByDescending(x => x.Tarih) : tarihsizSonda.ThenBy(x => x.Tarih))
                .ThenBy(x => x.Satir.Ceki.Proje.ProjeNo)
                .ThenBy(x => string.IsNullOrWhiteSpace(x.Satir.FiiliSandikNo) ? x.Satir.CekideGecenSandikNo : x.Satir.FiiliSandikNo)
                .ThenBy(x => x.Satir.SiraNo)
                .ThenBy(x => x.Satir.Id);
        }

        private async Task<HashSet<int>> SahayaAktarilanlarAsync(List<UrunSatiri> satirlar, CancellationToken cancellationToken)
        {
            var kokSatirlar = satirlar
                .Where(x => x.ProjeTipiId == (int)ProjeTipi.Normal && !x.KaynakCekiSatiriId.HasValue)
                .Select(x => x.Id)
                .ToList();
            if (kokSatirlar.Count == 0)
                return [];
            var map = await sahaTamamlamaService.GetAktifTamamlamaMapAsync(kokSatirlar, cancellationToken);
            return map.Keys.ToHashSet();
        }

        private GridSahaUrunDto Esle(UrunSatiri x, bool sahayaAktarildi, GridSonMalKabul? sonMalKabul, IrsaliyeBilgisi irsaliye)
        {
            var girebilir = irsaliye.Girebilirler.GetValueOrDefault(x.Id);
            var irsaliyesizler = irsaliye.Irsaliyesizler.GetValueOrDefault(x.Id) ?? [];
            // Yoldaki miktar saf kuralla hesaplanır; bekleyen miktar SQL ikizinden gelir (eşdeğerlik testle sabit).
            var yolda = GridSahaBekleyenKurali.YoldakiMiktar(new CekiSatiri
            {
                GridGelenAdet = x.GridGelenAdet,
                GelenMiktar = x.GelenMiktar,
                GridSevkDurumuId = x.GridSevkDurumuId,
                GridSevkMiktari = x.GridSevkMiktari,
                AktifGridSevkKarsilananMiktari = x.AktifGridSevkKarsilananMiktari,
                AktifGridSevkPartisiErkenSonuclandirildiMi = x.AktifGridSevkPartisiErkenSonuclandirildiMi,
                UcKDurumuId = x.UcKDurumuId
            });
            return new GridSahaUrunDto
            {
                CekiSatiriId = x.Id,
                ProjeId = x.ProjeId,
                ProjeNo = x.ProjeNo,
                ProjeTipiId = x.ProjeTipiId,
                Musteri = x.Musteri,
                SandikNo = string.IsNullOrWhiteSpace(x.FiiliSandikNo) ? x.CekideGecenSandikNo : x.FiiliSandikNo!,
                SiraNo = x.SiraNo,
                BarkodNo = x.BarkodNo,
                OlcuResmiPozNo = x.OlcuResmiPozNo,
                Aciklama = x.Aciklama,
                Birim = lookupCache.GetDeger<LookupBirim>(x.BirimId),
                IstenenAdet = x.IstenenAdet,
                GridGelenAdet = x.GridGelenAdet,
                TrafoSevkAdet = x.TrafoSevkAdet,
                UcKGelenMiktar = x.GelenMiktar,
                YoldakiMiktar = yolda,
                GriddeBekleyenMiktar = x.Bekleyen,
                GridDurumuId = x.GridDurumuId,
                GridDurumuMetni = lookupCache.GetDeger<LookupGridDurum>(x.GridDurumuId),
                GridSevkDurumuId = x.GridSevkDurumuId,
                GridSevkDurumuMetni = lookupCache.GetDeger<LookupGridSevkDurum>(x.GridSevkDurumuId),
                SonMalKabulTarihi = sonMalKabul?.Tarih,
                SonMalKabulPersoneli = sonMalKabul?.KullaniciAdi,
                SahayaAktarildiMi = sahayaAktarildi,
                GridAciklama = x.GridAciklama,
                IrsaliyeyeGirebilirMiktar = girebilir?.Miktar ?? 0m,
                IrsaliyeEngeli = girebilir?.Engel,
                IrsaliyesizYoldaMiktar = irsaliyesizler.Sum(k => k.Miktar),
                IrsaliyesizKayitIdler = irsaliyesizler.Select(k => k.KayitId).ToList(),
                IrsaliyesizKayitlar = irsaliyesizler.ToList(),
                AktifSevkSeferleri = irsaliye.Seferler.GetValueOrDefault(x.Id) ?? []
            };
        }

        private sealed record IrsaliyeBilgisi(
            IReadOnlyDictionary<int, GridIrsaliyeGirebilir> Girebilirler,
            IReadOnlyDictionary<int, IReadOnlyList<GridIrsaliyesizKayit>> Irsaliyesizler,
            IReadOnlyDictionary<int, IReadOnlyList<GridSatirSeferi>> Seferler);

        private sealed class TarihliSatir
        {
            public CekiSatiri Satir { get; init; } = null!;
            public DateTime? Tarih { get; init; }
        }

        private sealed class OzetSatiri
        {
            public int ProjeId { get; init; }
            public int GridDurumuId { get; init; }
            public decimal Bekleyen { get; init; }
        }

        private sealed class UrunSatiri
        {
            public int Id { get; init; }
            public int ProjeId { get; init; }
            public string ProjeNo { get; init; } = string.Empty;
            public int ProjeTipiId { get; init; }
            public string Musteri { get; init; } = string.Empty;
            public string? FiiliSandikNo { get; init; }
            public string CekideGecenSandikNo { get; init; } = string.Empty;
            public int SiraNo { get; init; }
            public string BarkodNo { get; init; } = string.Empty;
            public string? OlcuResmiPozNo { get; init; }
            public string Aciklama { get; init; } = string.Empty;
            public int BirimId { get; init; }
            public decimal IstenenAdet { get; init; }
            public decimal GridGelenAdet { get; init; }
            public decimal TrafoSevkAdet { get; init; }
            public decimal GelenMiktar { get; init; }
            public int GridDurumuId { get; init; }
            public int GridSevkDurumuId { get; init; }
            public decimal? GridSevkMiktari { get; init; }
            public decimal? AktifGridSevkKarsilananMiktari { get; init; }
            public bool? AktifGridSevkPartisiErkenSonuclandirildiMi { get; init; }
            public int UcKDurumuId { get; init; }
            public int? KaynakCekiSatiriId { get; init; }
            public string? GridAciklama { get; init; }
            public decimal Bekleyen { get; init; }
        }
    }
}
