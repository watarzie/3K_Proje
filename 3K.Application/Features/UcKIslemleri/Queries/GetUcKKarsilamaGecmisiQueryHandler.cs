using System.Globalization;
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
    /// Karşılama kayıtlarını <see cref="IUcKHareketOkuyucu.KarsilamaHareketleriAsync"/> ile (canlı ∪ arşiv, tarihe göre,
    /// sayfalı) okur; çeki satırı referanslı kayıtlara ürün/sandık bilgisini, projelere tipini ekler, önceki ve yeni 3K
    /// durumunu lookup metnine çevirir ve açıklamadaki "Karşılanan:" ekini ayrıştırır. Proje kimliği ve numarası okuyucuda
    /// kaydın çeki satırından tamamlanır. Eski toplu kayıt "Toplu Tam Geldi (n ürün)" olarak döner. Durum değiştirmez.
    /// </summary>
    public sealed class GetUcKKarsilamaGecmisiQueryHandler(
        IUcKHareketOkuyucu hareketOkuyucu,
        IUnitOfWork unitOfWork,
        IReadQueryExecutor queryExecutor,
        ILookupCacheService lookupCache,
        IProjeGorunurlukService gorunurluk)
        : IRequestHandler<GetUcKKarsilamaGecmisiQuery, Result<UcKKarsilamaGecmisiDto>>
    {
        /// <summary>Eski toplu durum güncellemesinin işlem adı (yalnız Tam Geldi yazar).</summary>
        private const string TopluIslemMetni = "Toplu Tam Geldi";

        public async Task<Result<UcKKarsilamaGecmisiDto>> Handle(GetUcKKarsilamaGecmisiQuery request, CancellationToken cancellationToken)
        {
            var sayfa = Math.Max(request.PageNumber, 1);
            var sayfaBoyutu = Math.Clamp(request.PageSize, 1, 100);
            var (baslangic, bitis) = request.EtkinAralik(TurkeyTime.Now);

            var sonuc = await hareketOkuyucu.KarsilamaHareketleriAsync(
                new UcKHareketFiltresi(
                    baslangic,
                    bitis.AddDays(1),
                    UcKKarsilamaTuru.Cevir(request.Tur),
                    request.KullaniciId,
                    request.ProjeId,
                    string.IsNullOrWhiteSpace(request.Arama) ? null : request.Arama.Trim(),
                    sayfa,
                    sayfaBoyutu),
                await gorunurluk.KapsamAsync(cancellationToken),
                cancellationToken);

            var satirlar = await SatirBilgileriAsync(sonuc.Kayitlar, cancellationToken);
            var projeTipleri = await ProjeTipleriAsync(sonuc.Kayitlar, cancellationToken);

            return Result<UcKKarsilamaGecmisiDto>.Success(new UcKKarsilamaGecmisiDto
            {
                Baslangic = baslangic,
                Bitis = bitis,
                Liste = new PaginatedList<UcKKarsilamaHareketDto>(
                    sonuc.Kayitlar.Select(k => Esle(k, satirlar, projeTipleri)).ToList(), sonuc.ToplamKayit, sayfa, sayfaBoyutu),
                PersonelOzeti = sonuc.PersonelOzeti
                    .Select(p => new UcKKarsilamaPersonelDto
                    {
                        KullaniciId = p.KullaniciId,
                        KullaniciAdi = p.KullaniciAdi,
                        KayitSayisi = p.KayitSayisi,
                        KarsilananAdet = p.KarsilananAdet
                    })
                    .ToList()
            });
        }

        private static bool TopluKayit(UcKHareketKaydi k) => k.ReferansTipi == UcKHareketSabitleri.TopluReferansi;

        private static int? CekiSatiriId(UcKHareketKaydi k) =>
            k.ReferansTipi == UcKHareketSabitleri.CekiSatiriReferansi &&
            int.TryParse(k.ReferansId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                ? id
                : null;

        private async Task<Dictionary<int, SatirBilgisi>> SatirBilgileriAsync(IReadOnlyList<UcKHareketKaydi> kayitlar, CancellationToken cancellationToken)
        {
            var idler = kayitlar.Select(CekiSatiriId).Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
            if (idler.Length == 0)
                return [];
            var satirlar = await queryExecutor.ToListAsync(
                queryExecutor.AsNoTracking(unitOfWork.GetRepository<CekiSatiri>().Queryable())
                    .Where(cs => idler.Contains(cs.Id))
                    .Select(cs => new SatirBilgisi
                    {
                        Id = cs.Id,
                        SiraNo = cs.SiraNo,
                        BarkodNo = cs.BarkodNo,
                        Aciklama = cs.Aciklama,
                        FiiliSandikNo = cs.FiiliSandikNo,
                        CekideGecenSandikNo = cs.CekideGecenSandikNo
                    }),
                cancellationToken);
            return satirlar.ToDictionary(x => x.Id);
        }

        private async Task<Dictionary<int, int>> ProjeTipleriAsync(IReadOnlyList<UcKHareketKaydi> kayitlar, CancellationToken cancellationToken)
        {
            var projeIdler = kayitlar.Select(k => k.ProjeId).Distinct().ToArray();
            if (projeIdler.Length == 0)
                return [];
            var projeler = await queryExecutor.ToListAsync(
                queryExecutor.AsNoTracking(unitOfWork.GetRepository<Proje>().Queryable())
                    .Where(p => projeIdler.Contains(p.Id))
                    .Select(p => new { p.Id, p.ProjeTipiId }),
                cancellationToken);
            return projeler.ToDictionary(x => x.Id, x => x.ProjeTipiId);
        }

        private UcKKarsilamaHareketDto Esle(UcKHareketKaydi k, Dictionary<int, SatirBilgisi> satirlar, Dictionary<int, int> projeTipleri)
        {
            var toplu = TopluKayit(k);
            var cekiSatiriId = toplu ? null : CekiSatiriId(k);
            SatirBilgisi? satir = cekiSatiriId.HasValue ? satirlar.GetValueOrDefault(cekiSatiriId.Value) : null;
            int? topluUrunSayisi = toplu
                ? (k.ReferansId ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Count()
                : null;

            string urunMetni;
            if (toplu)
                urunMetni = $"{TopluIslemMetni} ({topluUrunSayisi} ürün)";
            else if (satir != null)
                urunMetni = $"{(string.IsNullOrWhiteSpace(satir.BarkodNo) ? $"#{satir.SiraNo}" : satir.BarkodNo)} - {satir.Aciklama}";
            else
                urunMetni = k.ReferansMetni ?? "Silinmiş ürün";

            return new UcKKarsilamaHareketDto
            {
                Anahtar = (k.ArsivdenMi ? "A-" : "C-") + k.Id.ToString(CultureInfo.InvariantCulture),
                Tarih = k.Tarih,
                KullaniciId = k.KullaniciId,
                KullaniciAdi = k.KullaniciAdi,
                ProjeId = k.ProjeId,
                ProjeNo = k.ProjeNo,
                ProjeTipiId = projeTipleri.TryGetValue(k.ProjeId, out var tip) ? tip : null,
                IslemMetni = toplu ? TopluIslemMetni : DurumMetni(k.YeniDeger) ?? k.Islem,
                UcKDurumuId = toplu ? null : DurumKimligi(k.YeniDeger),
                TopluMu = toplu || k.Islem.StartsWith(UcKHareketSabitleri.TopluIslemOneki, StringComparison.Ordinal),
                // Satır silinmişse kimlik dönmez (DTO sözleşmesi); ekran artık olmayan satıra bağlantı kurmaz.
                CekiSatiriId = satir?.Id,
                UrunMetni = urunMetni,
                SandikNo = satir == null ? null : string.IsNullOrWhiteSpace(satir.FiiliSandikNo) ? satir.CekideGecenSandikNo : satir.FiiliSandikNo,
                OncekiDurumMetni = toplu ? null : DurumMetni(k.EskiDeger),
                KarsilananAdet = toplu ? null : UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir(k.Aciklama),
                TopluUrunSayisi = topluUrunSayisi,
                Aciklama = k.Aciklama
            };
        }

        /// <summary>Hareketteki 3K durum kimliği ("2" → 2); sayı ya da tanımlı durum değilse null.</summary>
        private static int? DurumKimligi(string? deger) =>
            int.TryParse(deger, NumberStyles.Integer, CultureInfo.InvariantCulture, out var durum) && Enum.IsDefined(typeof(UcKDurum), durum)
                ? durum
                : null;

        /// <summary>Hareketteki 3K durum kimliğini lookup metnine çevirir ("2" → "Tam Geldi"); sayı değilse null.</summary>
        private string? DurumMetni(string? deger)
        {
            if (DurumKimligi(deger) is not { } durum)
                return null;
            var metin = lookupCache.GetDeger<LookupUcKDurum>(durum);
            return string.IsNullOrWhiteSpace(metin) || metin == "?" ? null : metin;
        }

        private sealed class SatirBilgisi
        {
            public int Id { get; init; }
            public int SiraNo { get; init; }
            public string BarkodNo { get; init; } = string.Empty;
            public string Aciklama { get; init; } = string.Empty;
            public string? FiiliSandikNo { get; init; }
            public string CekideGecenSandikNo { get; init; } = string.Empty;
        }
    }
}
