using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.UcKIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.UcKIslemleri.Queries
{
    /// <summary>
    /// 3K'da bulunan ürünleri veritabanında süzer, sıralar ve sayfalar (3K Sahası'ndaki, sandığa konan ve sandık dışındaki
    /// miktar <see cref="UcKSorgulari"/> ile SQL'de hesaplanır; Kapandı sandığa konan düşülür, tahsissiz satırın sandığı
    /// Kapandı ise satır görünmez). Sevk kilidi dışlaması Grid iş listesi ve Grid Sahası ile ortaktır;
    /// aktif saha aktarımlı normal kök satır düşmez, rozetle işaretlenir. Son karşılamanın tarihi ve personeli yalnız
    /// sayfadaki satırlar için hareket geçmişinden okunur (karşılama tarihi saklanmaz); son karşılamaya göre sıralama ve
    /// tarih süzgeci ise gruplanmış son tarih sol birleştirilerek SQL'de yapılır. Özet arama ve süzgeçlerden bağımsızdır.
    /// Durum değiştirmez.
    /// </summary>
    public sealed class GetUcKSahaUrunleriQueryHandler(
        IUnitOfWork unitOfWork,
        IReadQueryExecutor queryExecutor,
        ILookupCacheService lookupCache,
        ISahaTamamlamaService sahaTamamlamaService,
        IUcKHareketOkuyucu hareketOkuyucu,
        IProjeGorunurlukService gorunurluk)
        : IRequestHandler<GetUcKSahaUrunleriQuery, Result<UcKSahaUrunleriDto>>
    {
        public async Task<Result<UcKSahaUrunleriDto>> Handle(GetUcKSahaUrunleriQuery request, CancellationToken cancellationToken)
        {
            var sayfa = Math.Max(request.PageNumber, 1);
            var sayfaBoyutu = Math.Clamp(request.PageSize, 1, 100);
            var bugun = TurkeyTime.Now.Date;

            // Y-21: liste, toplam ve özet sayılar yalnız görünen projelerden.
            var gorunurKapsam = await gorunurluk.KapsamAsync(cancellationToken);
            var mevcut = queryExecutor.AsNoTracking(
                GridSorgulari.SevkKilidiDisinda(unitOfWork.GetRepository<CekiSatiri>().Queryable())
                    .Gorunenler(gorunurKapsam)
                    .Where(UcKSorgulari.SahadaGorunurIfadesi));

            // Özet tek satırlık toplama sorgusuyla veritabanında hesaplanır (kapsam büyüdükçe satırlar belleğe taşınmaz);
            // boş kümede grup oluşmaz, özet sıfırdır.
            var ozet = (await queryExecutor.ToListAsync(
                mevcut
                    .Select(UcKSorgulari.MiktarlarIle((cs, sahadaki, konan, sandikDisi, kapali) => new OzetSatiri
                    {
                        ProjeId = cs.Ceki.ProjeId,
                        UcKMevcut = sahadaki,
                        SandikDisi = sandikDisi
                    }))
                    .GroupBy(_ => 1)
                    .Select(g => new OzetToplami
                    {
                        SatirSayisi = g.Count(),
                        ToplamMiktar = g.Sum(x => x.UcKMevcut),
                        ProjeSayisi = g.Select(x => x.ProjeId).Distinct().Count(),
                        SandikDisiSatir = g.Count(x => x.SandikDisi > 0m)
                    })
                    .Take(1),
                cancellationToken)).FirstOrDefault() ?? new OzetToplami();
            var bugunKarsilama = await hareketOkuyucu.KarsilamaSayisiAsync(bugun, bugun.AddDays(1), gorunurKapsam, cancellationToken);

            var kapsam = UcKSahaKapsami.SandikDisiMi(request.Kapsam)
                ? mevcut.Where(UcKSorgulari.SandikDisiPozitifIfadesi)
                : mevcut;
            var filtreli = Suz(kapsam, request);
            var tariheGoreSirala = UcKSahaSiralama.Normalize(request.Siralama) == UcKSahaSiralama.SonKarsilama;
            int toplam;
            IQueryable<CekiSatiri> sayfaSorgusu;
            if (tariheGoreSirala || request.KarsilamaBaslangic.HasValue || request.KarsilamaBitis.HasValue)
            {
                // Son karşılama tarihi gerekiyorsa (sıralama ya da süzgeç) hareketlerden gruplanmış tarih sol birleştirilir.
                var tarihli = TariheGoreSuz(KarsilamaTarihiyle(filtreli), request);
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
                    .Select(UcKSorgulari.MiktarlarIle((cs, sahadaki, konan, sandikDisi, kapali) => new UrunSatiri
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
                        GelenMiktar = cs.GelenMiktar,
                        StokKarsilanan = cs.StokKarsilanan,
                        ProjeKarsilanan = cs.ProjeKarsilanan,
                        TedarikciKarsilanan = cs.TedarikciKarsilanan,
                        ProjeGonderilen = cs.ProjeGonderilen,
                        TrafoSevkAdet = cs.TrafoSevkAdet,
                        HataliMiktar = cs.HataliMiktar,
                        DurumId = cs.DurumId,
                        GridDurumuId = cs.GridDurumuId,
                        UcKDurumuId = cs.UcKDurumuId,
                        UcKKarsilamaTipiId = cs.UcKKarsilamaTipiId,
                        KaynakCekiSatiriId = cs.KaynakCekiSatiriId,
                        UcKAciklama = cs.UcKAciklama,
                        UcKMevcut = sahadaki,
                        SandigaKonan = konan,
                        SandikDisi = sandikDisi,
                        KapaliSandikta = kapali
                    })),
                cancellationToken);

            var sahayaAktarilanlar = await SahayaAktarilanlarAsync(satirlar, cancellationToken);
            var sonKarsilamalar = await hareketOkuyucu.SonKarsilamalariAsync(satirlar.Select(x => x.Id).ToList(), cancellationToken);

            return Result<UcKSahaUrunleriDto>.Success(new UcKSahaUrunleriDto
            {
                Ozet = new UcKSahaOzetDto
                {
                    SatirSayisi = ozet.SatirSayisi,
                    ToplamMiktar = ozet.ToplamMiktar,
                    ProjeSayisi = ozet.ProjeSayisi,
                    SandikDisiSatir = ozet.SandikDisiSatir,
                    BugunKarsilama = bugunKarsilama
                },
                Liste = new PaginatedList<UcKSahaUrunDto>(
                    satirlar.Select(x => Esle(x, sahayaAktarilanlar.Contains(x.Id), sonKarsilamalar.GetValueOrDefault(x.Id))).ToList(),
                    toplam,
                    sayfa,
                    sayfaBoyutu)
            });
        }

        private static IQueryable<CekiSatiri> Suz(IQueryable<CekiSatiri> sorgu, GetUcKSahaUrunleriQuery request)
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
            if (request.UcKDurumuId is > 0)
            {
                var durum = request.UcKDurumuId.Value;
                // Fazla Geldi'de satırın güncel 3K durumu Tam Geldi yazılır; Fazla Geldi yalnız karşılama tipinde kalır.
                // Bu yüzden Fazla Geldi seçilince karşılama tipi de eşleşir (öteki durumlarda yalnız güncel durum).
                sorgu = durum == (int)UcKDurum.FazlaGeldi
                    ? sorgu.Where(cs => cs.UcKDurumuId == durum || cs.UcKKarsilamaTipiId == durum)
                    : sorgu.Where(cs => cs.UcKDurumuId == durum);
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

        private static IOrderedQueryable<CekiSatiri> Sirala(IQueryable<CekiSatiri> sorgu, GetUcKSahaUrunleriQuery request)
        {
            var azalan = request.Azalan;
            IOrderedQueryable<CekiSatiri> sirali = UcKSahaSiralama.Normalize(request.Siralama) switch
            {
                UcKSahaSiralama.Miktar => azalan
                    ? sorgu.OrderByDescending(UcKSorgulari.SahadakiIfadesi)
                    : sorgu.OrderBy(UcKSorgulari.SahadakiIfadesi),
                UcKSahaSiralama.Sandik => azalan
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

        /// <summary>Satıra en son karşılama tarihini ekler (canlı ∪ arşiv); karşılama kaydı olmayan satırda tarih boştur.</summary>
        private IQueryable<TarihliSatir> KarsilamaTarihiyle(IQueryable<CekiSatiri> sorgu) =>
            from cs in sorgu
            join son in hareketOkuyucu.SonKarsilamaTarihleri() on cs.Id.ToString() equals son.ReferansId into eslesen
            from son in eslesen.DefaultIfEmpty()
            select new TarihliSatir { Satir = cs, Tarih = son != null ? son.Tarih : null };

        /// <summary>Son karşılama tarihi aralığı (gün, iki uç dahil); süzgeç verilince tarihi olmayan satır düşer.</summary>
        private static IQueryable<TarihliSatir> TariheGoreSuz(IQueryable<TarihliSatir> sorgu, GetUcKSahaUrunleriQuery request)
        {
            if (request.KarsilamaBaslangic.HasValue)
            {
                var baslangic = request.KarsilamaBaslangic.Value.Date;
                sorgu = sorgu.Where(x => x.Tarih >= baslangic);
            }
            if (request.KarsilamaBitis.HasValue)
            {
                var bitisHaric = request.KarsilamaBitis.Value.Date.AddDays(1);
                sorgu = sorgu.Where(x => x.Tarih < bitisHaric);
            }
            return sorgu;
        }

        /// <summary>
        /// Son karşılama tarihine göre sıralar; tarihi olmayan satırlar iki yönde de sondadır, eşitlikte proje, sandık, sıra.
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

        private UcKSahaUrunDto Esle(UrunSatiri x, bool sahayaAktarildi, UcKSonKarsilama? sonKarsilama)
        {
            // Kalan miktar entity kuralıyla (Grid İptal/Kapandı 0, hatalı ürün en az 1) hesaplanır; kural iki yerde yazılmaz.
            var kalan = new CekiSatiri
            {
                IstenenAdet = x.IstenenAdet,
                GelenMiktar = x.GelenMiktar,
                StokKarsilanan = x.StokKarsilanan,
                ProjeKarsilanan = x.ProjeKarsilanan,
                TedarikciKarsilanan = x.TedarikciKarsilanan,
                ProjeGonderilen = x.ProjeGonderilen,
                TrafoSevkAdet = x.TrafoSevkAdet,
                HataliMiktar = x.HataliMiktar,
                DurumId = x.DurumId,
                GridDurumuId = x.GridDurumuId
            }.KalanMiktar;
            // Karşılama tipi Bekliyor (varsayılan) ise satırda bir karşılama tipi yoktur.
            int? karsilamaTipi = x.UcKKarsilamaTipiId > 0 && x.UcKKarsilamaTipiId != (int)UcKDurum.Bekliyor ? x.UcKKarsilamaTipiId : null;
            return new UcKSahaUrunDto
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
                GelenMiktar = x.GelenMiktar,
                StokKarsilanan = x.StokKarsilanan,
                ProjeKarsilanan = x.ProjeKarsilanan,
                TedarikciKarsilanan = x.TedarikciKarsilanan,
                ProjeGonderilen = x.ProjeGonderilen,
                UcKMevcutMiktar = x.UcKMevcut,
                SandigaKonanMiktar = x.SandigaKonan,
                SandikDisiMiktar = x.SandikDisi,
                KapaliSandiktakiMiktar = x.KapaliSandikta,
                KalanMiktar = kalan,
                GridDurumuId = x.GridDurumuId,
                GridDurumuMetni = lookupCache.GetDeger<LookupGridDurum>(x.GridDurumuId),
                UcKDurumuId = x.UcKDurumuId,
                UcKDurumuMetni = lookupCache.GetDeger<LookupUcKDurum>(x.UcKDurumuId),
                UcKKarsilamaTipiId = karsilamaTipi,
                UcKKarsilamaTipiMetni = karsilamaTipi.HasValue ? lookupCache.GetDeger<LookupUcKDurum>(karsilamaTipi.Value) : null,
                SonKarsilamaTarihi = sonKarsilama?.Tarih,
                SonKarsilamaPersoneli = sonKarsilama?.KullaniciAdi,
                SahayaAktarildiMi = sahayaAktarildi,
                UcKAciklama = x.UcKAciklama
            };
        }

        private sealed class TarihliSatir
        {
            public CekiSatiri Satir { get; init; } = null!;
            public DateTime? Tarih { get; init; }
        }

        private sealed class OzetSatiri
        {
            public int ProjeId { get; init; }
            public decimal UcKMevcut { get; init; }
            public decimal SandikDisi { get; init; }
        }

        private sealed class OzetToplami
        {
            public int SatirSayisi { get; init; }
            public decimal ToplamMiktar { get; init; }
            public int ProjeSayisi { get; init; }
            public int SandikDisiSatir { get; init; }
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
            public decimal GelenMiktar { get; init; }
            public decimal StokKarsilanan { get; init; }
            public decimal ProjeKarsilanan { get; init; }
            public decimal TedarikciKarsilanan { get; init; }
            public decimal ProjeGonderilen { get; init; }
            public decimal TrafoSevkAdet { get; init; }
            public decimal HataliMiktar { get; init; }
            public int DurumId { get; init; }
            public int GridDurumuId { get; init; }
            public int UcKDurumuId { get; init; }
            public int UcKKarsilamaTipiId { get; init; }
            public int? KaynakCekiSatiriId { get; init; }
            public string? UcKAciklama { get; init; }
            public decimal UcKMevcut { get; init; }
            public decimal SandigaKonan { get; init; }
            public decimal SandikDisi { get; init; }
            public decimal KapaliSandikta { get; init; }
        }
    }
}
