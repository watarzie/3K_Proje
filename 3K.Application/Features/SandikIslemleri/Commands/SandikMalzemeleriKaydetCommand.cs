using System.Globalization;
using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Commands
{
    /// <summary>
    /// Sandığın bütün malzeme listesini tek seferde kaydeder (C-19): gövdedeki liste yeni hâldir; kimliği olan satır
    /// güncellenir, kimliksiz satır eklenir, gönderilmeyen satır silinir. Ekranda görülen <see cref="Surum"/> güncel
    /// değilse 409. Sevk edilmiş, kilitli projedeki (sevk sonrası düzeltme dışında) ya da geçerli kalite onaylı sandıkta 400
    /// (<see cref="SandikMalzemeKurali.DuzenlemeHatasi"/>). Onay kuyruğuna alınmaz.
    /// Yetki: <c>sandik-malzeme-kullanimi</c> W ve sandığın gerçek proje tipinin 3K/sandık okuma izni.
    /// </summary>
    public sealed class SandikMalzemeleriKaydetCommand : IRequest<Result<SandikMalzemeListesiDto>>, ISecuredRequest
    {
        /// <summary>Rotadan gelir.</summary>
        public int SandikId { get; set; }
        public string? Surum { get; set; }
        public List<SandikMalzemeKaydetSatiriDto> Satirlar { get; set; } = [];
    }

    /// <summary>
    /// Kaydetme tek transaction'dadır (<c>ExecuteAtomicAsync</c>): önce kalite onayı sandık kilidi
    /// (<see cref="ISandikKaliteOnayKilidi"/>) alınır, sonra sandık, geçerli onay, malzeme satırları ve sürüm okunur.
    /// Onay verme/kaldırma aynı kilidi alır; Serializable'da kilidi bekleyen tarafın anlık görüntüsü kilitten önce
    /// alındığından iki taraf da öbürünün tablosunu okur (onay komutu malzeme satırlarını,
    /// <see cref="SandikKaliteOnayIslemi"/>) ve eşzamanlı onay ile malzeme yazımından sonra commit eden serileştirme
    /// hatasıyla 409 alır: onaylanmış sandığın malzemesi sessizce değişmez. Grid/3K iş transaction'ı bu kilidi almaz.
    /// </summary>
    public sealed class SandikMalzemeleriKaydetCommandHandler(
        IUnitOfWork unitOfWork,
        IReadQueryExecutor readQueries,
        ICurrentUserService currentUser,
        ILookupCacheService lookup,
        ISandikKaliteOnayKilidi? kilit = null) : IRequestHandler<SandikMalzemeleriKaydetCommand, Result<SandikMalzemeListesiDto>>
    {
        public async Task<Result<SandikMalzemeListesiDto>> Handle(SandikMalzemeleriKaydetCommand request, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result<SandikMalzemeListesiDto>.Failure("Oturum açmanız gerekiyor.", 401);

            // Doğrulayıcıyla aynı Core kuralı; handler doğrudan çağrıldığında da geçersiz liste yazılmaz.
            if (request.Satirlar is null || request.Satirlar.Any(s => s is null))
                return Result<SandikMalzemeListesiDto>.Failure(SandikMalzemeKurali.SatirKimligiGecersizMesaji);
            var yeniSatirlar = request.Satirlar.Select(s => s.Satir()).ToList();
            if (SandikMalzemeKurali.ListeHatasi(yeniSatirlar) is { } listeHatasi)
                return Result<SandikMalzemeListesiDto>.Failure(listeHatasi);
            if (request.Surum?.Trim() is not { Length: > 0 } surum)
                return Result<SandikMalzemeListesiDto>.Failure(SandikMalzemeKurali.SurumBosMesaji);

            try
            {
                return await unitOfWork.ExecuteAtomicAsync(
                    ct => KaydetAsync(request.SandikId, surum, yeniSatirlar, kullaniciId, ct), cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                // Eşzamanlı onay ya da başka bir malzeme kaydı: Serializable transaction geri alındı, hiçbir şey yazılmadı.
                return Result<SandikMalzemeListesiDto>.Failure(SandikMalzemeKurali.EszamanliDegisiklikMesaji, 409);
            }
        }

        private async Task<Result<SandikMalzemeListesiDto>> KaydetAsync(
            int sandikId, string surum, List<SandikMalzemeSatiri> yeniSatirlar, int kullaniciId, CancellationToken ct)
        {
            if (kilit != null)
                await kilit.KilitleAsync([sandikId], ct);
            var sandik = (await unitOfWork.GetRepository<Sandik>().FindAsync(s => s.Id == sandikId)).FirstOrDefault();
            if (sandik == null)
                return Result<SandikMalzemeListesiDto>.Failure("Sandık bulunamadı.", 404);

            var onayli = await SandikMalzemeListesi.GecerliKaliteOnayiVarMiAsync(unitOfWork, sandik);
            // Malzeme satırı proje kilidi interceptor'ının zincirinde değildir; kilit ve sahaya aktarım kaynağı burada denetlenir.
            if (await SandikMalzemeListesi.DuzenlemeHatasiAsync(unitOfWork, readQueries, sandik, onayli, ct) is { } duzenlemeHatasi)
                return Result<SandikMalzemeListesiDto>.Failure(duzenlemeHatasi);

            var repo = unitOfWork.GetRepository<SandikMalzemeKullanimi>();
            // İzlenen satırlar (Queryable): güncellenen satır doğrudan değiştirilir, ayrı örnek Update edilmez.
            var izlenen = await readQueries.ToListAsync(repo.Queryable().Where(m => m.SandikId == sandik.Id), ct);
            if (SandikMalzemeKurali.Surum(izlenen) != surum)
                return Result<SandikMalzemeListesiDto>.Failure(SandikMalzemeKurali.EszamanliDegisiklikMesaji, 409);
            var mevcutlar = izlenen.ToDictionary(s => s.Id);
            if (yeniSatirlar.Any(s => s.Id is int id && !mevcutlar.ContainsKey(id)))
                return Result<SandikMalzemeListesiDto>.Failure(SandikMalzemeKurali.SatirBulunamadiMesaji);

            var eskiOzet = Ozet(izlenen);
            int eklenen = 0, degisen = 0;
            var kalanlar = new List<SandikMalzemeKullanimi>();
            for (var i = 0; i < yeniSatirlar.Count; i++)
            {
                var yeni = yeniSatirlar[i];
                var ad = SandikMalzemeKurali.Normalize(yeni.MalzemeAdi)!;
                var aciklama = SandikMalzemeKurali.Normalize(yeni.Aciklama);
                var sira = i + 1;
                if (yeni.Id is int id)
                {
                    var satir = mevcutlar[id];
                    if (satir.MalzemeAdi != ad || satir.BirimId != yeni.BirimId || satir.Miktar != yeni.Miktar ||
                        satir.Aciklama != aciklama || satir.Sira != sira)
                    {
                        satir.MalzemeAdi = ad;
                        satir.BirimId = yeni.BirimId;
                        satir.Miktar = yeni.Miktar;
                        satir.Aciklama = aciklama;
                        satir.Sira = sira;
                        degisen++;
                    }
                    kalanlar.Add(satir);
                }
                else
                {
                    var satir = new SandikMalzemeKullanimi
                    {
                        SandikId = sandik.Id, MalzemeAdi = ad, BirimId = yeni.BirimId, Miktar = yeni.Miktar, Aciklama = aciklama,
                        Sira = sira
                    };
                    await repo.AddAsync(satir);
                    kalanlar.Add(satir);
                    eklenen++;
                }
            }
            var silinenler = izlenen.Where(s => !yeniSatirlar.Any(y => y.Id == s.Id)).ToList();
            foreach (var silinen in silinenler)
                repo.Remove(silinen);

            // Değişiklik yoksa hiçbir şey yazılmaz (hareket de); yanıt güncel listedir.
            if (eklenen + degisen + silinenler.Count == 0)
                return Result<SandikMalzemeListesiDto>.Success(SandikMalzemeListesi.Dto(sandik, onayli, null, izlenen, lookup));

            await unitOfWork.GetRepository<HareketGecmisi>().AddAsync(new HareketGecmisi
            {
                ProjeId = sandik.ProjeId,
                KullaniciId = kullaniciId,
                Tarih = TurkeyTime.Now,
                ReferansTipi = "Sandik",
                ReferansId = sandik.Id.ToString(CultureInfo.InvariantCulture),
                ReferansMetni = $"No: {sandik.SandikNo}",
                Islem = "Sandık Malzemesi Güncellendi",
                EskiDeger = eskiOzet,
                YeniDeger = Ozet(kalanlar),
                Aciklama = $"Sandık {sandik.SandikNo} malzeme listesi güncellendi: {eklenen} eklendi, {degisen} değişti, " +
                    $"{silinenler.Count} silindi."
            });
            await unitOfWork.SaveChangesAsync(ct);

            return Result<SandikMalzemeListesiDto>.Success(SandikMalzemeListesi.Dto(sandik, onayli, null, kalanlar, lookup));
        }

        /// <summary>Hareket geçmişindeki liste özeti: "Çivi: 2 Kg; Bant: 3 Metre" (boşsa "-").</summary>
        private string Ozet(IEnumerable<SandikMalzemeKullanimi> satirlar)
        {
            var parcalar = satirlar.OrderBy(s => s.Sira).ThenBy(s => s.Id)
                .Select(s => $"{s.MalzemeAdi}: {s.Miktar.ToString("0.####", CultureInfo.GetCultureInfo("tr-TR"))} " +
                    lookup.GetDeger<LookupBirim>(s.BirimId))
                .ToList();
            return parcalar.Count == 0 ? "-" : string.Join("; ", parcalar);
        }
    }
}
