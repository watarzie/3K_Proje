using System.Text.Json.Serialization;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Commands
{
    /// <summary>
    /// Kalite kontrol maddesi tanımı komutlarının ortak tabanı (C-20, parametrik liste). İzin <c>sandik-kalite-maddeleri</c>
    /// W; liste bütün proje tipleri için ortaktır (proje görünürlüğünden bağımsız). Yanıt güncel aktif listedir. Tanım
    /// değişikliği hiçbir sandığı değiştirmez: geçerli onaylar onaylı kalır, işaret kayıtları başlık kopyasıyla korunur.
    /// </summary>
    public abstract class KaliteMaddeTanimiIstegi : IRequest<Result<List<KaliteMaddeTanimiDto>>>, ISecuredRequest,
        IRequiresMenuPermission
    {
        public string RequiredMenuKod => YetkiKodlari.Sandik.KaliteMaddeleri;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
    }

    /// <summary>Listenin sonuna yeni madde ekler (en fazla 20 aktif madde).</summary>
    public sealed class KaliteMaddeTanimiEkleCommand : KaliteMaddeTanimiIstegi
    {
        public string Baslik { get; set; } = string.Empty;
        public string? Aciklama { get; set; }
    }

    /// <summary>Aktif maddenin başlığını ve açıklamasını değiştirir; geçmiş işaretler eski başlığın kopyasını taşır.</summary>
    public sealed class KaliteMaddeTanimiGuncelleCommand : KaliteMaddeTanimiIstegi
    {
        /// <summary>Rotadan gelir.</summary>
        [JsonIgnore]
        public int Id { get; set; }
        public string Baslik { get; set; } = string.Empty;
        public string? Aciklama { get; set; }
    }

    /// <summary>
    /// Maddeyi listeden kaldırır (pasifleştirir, silmez); kalan aktif maddeler boşluksuz yeniden sıralanır. Son aktif madde
    /// kaldırılamaz.
    /// </summary>
    public sealed class KaliteMaddeTanimiKaldirCommand : KaliteMaddeTanimiIstegi
    {
        public int Id { get; set; }
    }

    /// <summary>Aktif listenin yeni sırası: bütün aktif tanım kimlikleri tam bir kez, istenen sırayla.</summary>
    public sealed class KaliteMaddeTanimlariSiralaCommand : KaliteMaddeTanimiIstegi
    {
        public List<int> TanimIdleri { get; set; } = [];
    }

    /// <summary>
    /// Tanım komutları tek Serializable transaction'dadır: aktif liste izlenerek okunur, kural (<see cref="KaliteMaddeTanimKurali"/>)
    /// denetlenir, değişiklik yazılır. Eşzamanlı iki tanım değişikliğinden sonra yazan ya da aynı anda listeyi okuyan
    /// işaretleme ile çakışan işlem serileştirme ya da <c>xmin</c> hatası alır (409); kullanıcı ekranı yenileyip tekrar dener.
    /// Proje bağımsız olduğu için sandık hareket geçmişine (proje zorunlu) yazılmaz: kim ve ne zaman tanımın denetim
    /// alanlarında (ekleyen, son değiştiren/kaldıran), ne değişti yapılandırılmış bilgi log'unda kalır; işaret kayıtları
    /// işaret anındaki başlığı kopyalar.
    /// </summary>
    public sealed class KaliteMaddeTanimiCommandHandlers(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        IReadQueryExecutor readQueries,
        ILogger<KaliteMaddeTanimiCommandHandlers>? logger = null) :
        IRequestHandler<KaliteMaddeTanimiEkleCommand, Result<List<KaliteMaddeTanimiDto>>>,
        IRequestHandler<KaliteMaddeTanimiGuncelleCommand, Result<List<KaliteMaddeTanimiDto>>>,
        IRequestHandler<KaliteMaddeTanimiKaldirCommand, Result<List<KaliteMaddeTanimiDto>>>,
        IRequestHandler<KaliteMaddeTanimlariSiralaCommand, Result<List<KaliteMaddeTanimiDto>>>
    {
        private readonly ILogger _logger = logger ?? NullLogger<KaliteMaddeTanimiCommandHandlers>.Instance;

        public Task<Result<List<KaliteMaddeTanimiDto>>> Handle(KaliteMaddeTanimiEkleCommand request, CancellationToken cancellationToken) =>
            YurutAsync(async (aktifler, kullaniciId, ct) =>
            {
                if (KaliteMaddeTanimKurali.EklemeHatasi(aktifler.Count) is { } hata)
                    return Result<List<KaliteMaddeTanimiDto>>.Failure(hata);
                var tanim = new KaliteKontrolMaddeTanimi
                {
                    Baslik = KaliteMaddeTanimKurali.BaslikNormalize(request.Baslik),
                    Aciklama = KaliteMaddeTanimKurali.AciklamaNormalize(request.Aciklama),
                    Sira = aktifler.Count + 1,
                    AktifMi = true
                };
                await unitOfWork.GetRepository<KaliteKontrolMaddeTanimi>().AddAsync(tanim);
                await unitOfWork.SaveChangesAsync(ct);
                _logger.LogInformation(
                    "Kalite kontrol maddesi eklendi: tanım {TanimId}, sıra {Sira}, başlık {Baslik}; kullanıcı {KullaniciId}.",
                    tanim.Id, tanim.Sira, tanim.Baslik, kullaniciId);
                return Basari([.. aktifler, tanim]);
            }, cancellationToken);

        public Task<Result<List<KaliteMaddeTanimiDto>>> Handle(KaliteMaddeTanimiGuncelleCommand request, CancellationToken cancellationToken) =>
            YurutAsync(async (aktifler, kullaniciId, ct) =>
            {
                if (aktifler.FirstOrDefault(t => t.Id == request.Id) is not { } tanim)
                    return Result<List<KaliteMaddeTanimiDto>>.Failure(SandikKaliteMaddeKurali.MaddeBulunamadiMesaji, 404);
                var eskiBaslik = tanim.Baslik;
                tanim.Baslik = KaliteMaddeTanimKurali.BaslikNormalize(request.Baslik);
                tanim.Aciklama = KaliteMaddeTanimKurali.AciklamaNormalize(request.Aciklama);
                await unitOfWork.SaveChangesAsync(ct);
                _logger.LogInformation(
                    "Kalite kontrol maddesi düzenlendi: tanım {TanimId}, eski başlık {EskiBaslik}, yeni başlık {Baslik}; kullanıcı {KullaniciId}.",
                    tanim.Id, eskiBaslik, tanim.Baslik, kullaniciId);
                return Basari(aktifler);
            }, cancellationToken);

        public Task<Result<List<KaliteMaddeTanimiDto>>> Handle(KaliteMaddeTanimiKaldirCommand request, CancellationToken cancellationToken) =>
            YurutAsync(async (aktifler, kullaniciId, ct) =>
            {
                if (aktifler.FirstOrDefault(t => t.Id == request.Id) is not { } tanim)
                    return Result<List<KaliteMaddeTanimiDto>>.Failure(SandikKaliteMaddeKurali.MaddeBulunamadiMesaji, 404);
                if (KaliteMaddeTanimKurali.KaldirmaHatasi(aktifler.Count) is { } hata)
                    return Result<List<KaliteMaddeTanimiDto>>.Failure(hata);
                tanim.AktifMi = false;
                var kalanlar = aktifler.Where(t => t.Id != tanim.Id).ToList();
                SiraVer(kalanlar);
                await unitOfWork.SaveChangesAsync(ct);
                _logger.LogInformation(
                    "Kalite kontrol maddesi listeden kaldırıldı: tanım {TanimId}, başlık {Baslik}; kullanıcı {KullaniciId}.",
                    tanim.Id, tanim.Baslik, kullaniciId);
                return Basari(kalanlar);
            }, cancellationToken);

        public Task<Result<List<KaliteMaddeTanimiDto>>> Handle(KaliteMaddeTanimlariSiralaCommand request, CancellationToken cancellationToken) =>
            YurutAsync(async (aktifler, kullaniciId, ct) =>
            {
                if (KaliteMaddeTanimKurali.SiralamaHatasi(aktifler.Select(t => t.Id).ToList(), request.TanimIdleri) is { } hata)
                    return Result<List<KaliteMaddeTanimiDto>>.Failure(hata);
                var yeniSira = request.TanimIdleri.Select(id => aktifler.Single(t => t.Id == id)).ToList();
                SiraVer(yeniSira);
                await unitOfWork.SaveChangesAsync(ct);
                _logger.LogInformation(
                    "Kalite kontrol maddeleri yeniden sıralandı: {TanimIdleri}; kullanıcı {KullaniciId}.",
                    request.TanimIdleri, kullaniciId);
                return Basari(yeniSira);
            }, cancellationToken);

        /// <summary>
        /// Oturum denetimi, transaction, aktif listenin izlenerek okunması ve eşzamanlılık retleri (409) bütün tanım
        /// komutlarında aynıdır.
        /// </summary>
        private async Task<Result<List<KaliteMaddeTanimiDto>>> YurutAsync(
            Func<List<KaliteKontrolMaddeTanimi>, int, CancellationToken, Task<Result<List<KaliteMaddeTanimiDto>>>> islem,
            CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result<List<KaliteMaddeTanimiDto>>.Failure("Oturum açmanız gerekiyor.", 401);
            try
            {
                return await unitOfWork.ExecuteAtomicAsync(async ct =>
                {
                    // İzlenen okuma: değişiklik doğrudan bu örneklere yazılır (ayrı örnek Update edilmez).
                    var aktifler = (await readQueries.ToListAsync(unitOfWork.GetRepository<KaliteKontrolMaddeTanimi>().Queryable()
                            .Where(t => t.AktifMi), ct))
                        .OrderBy(t => t.Sira).ThenBy(t => t.Id)
                        .ToList();
                    return await islem(aktifler, kullaniciId, ct);
                }, cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                return Result<List<KaliteMaddeTanimiDto>>.Failure(KaliteMaddeTanimKurali.EszamanliDegisiklikMesaji, 409);
            }
        }

        /// <summary>Aktif maddelere verilen sırayla 1'den başlayan boşluksuz sıra yazar (yalnız değişenler güncellenir).</summary>
        private static void SiraVer(List<KaliteKontrolMaddeTanimi> sirali)
        {
            for (var i = 0; i < sirali.Count; i++)
                sirali[i].Sira = i + 1;
        }

        private static Result<List<KaliteMaddeTanimiDto>> Basari(IEnumerable<KaliteKontrolMaddeTanimi> aktifler) =>
            Result<List<KaliteMaddeTanimiDto>>.Success(KaliteMaddeTanimiOkuyucu.Dtolar(aktifler));
    }
}
