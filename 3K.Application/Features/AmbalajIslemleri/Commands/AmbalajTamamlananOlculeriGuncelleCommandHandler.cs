using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri.Commands;

/// <summary>
/// A8 "Tamamlanan ölçüleri sandıktan güncelle". Tamamlanan üretim fiziksel gerçekleşmedir; form yeniden oluşturma ve
/// arka plan senkronu onu kaynaktan tazelemez. Sandık ölçüsü hatalı girilmişse finansa doğru m³'ün gitmesi için bu
/// açık, kritik işlem projenin tamamlanmış kaynaklı kayıtlarını güncel sandıktan tazeler:
/// <list type="bullet">
/// <item>Kaynaktaki ad, cins, numara/adet ve ölçüsü değişmeyen kayıt dokunulmaz; hiç değişen yoksa hiçbir şey yazılmaz.</item>
/// <item>Kaynakta ölçüsü eksik ya da finans kaleminin (iptal edilmiş PO dahil) PO/fatura geçmişi olan bir sandık varsa
/// bütün işlem 409 alır ve hiçbir kayıt değişmez; PO'lu kalemin düzeltmesi Finans'ta yapılır.</item>
/// <item>Değişen kayda alan hareketi, gerçekleşmeye yeni sürüm (geçmiş sürüm korunur) ve kritik işlem kaydı yazılır;
/// finans kaleminin adedi, m³'ü ve net tutarı güncellenir, birim fiyat snapshot'ı korunur. Kayıt Tamamlandı ve
/// kaynak kilidi kapalı kalır.</item>
/// </list>
/// </summary>
public sealed class AmbalajTamamlananOlculeriGuncelleCommandHandler(
    IUnitOfWork unitOfWork,
    ICurrentUserService currentUser,
    IFinansUretimAktarimService finans,
    IRolService roller,
    AmbalajKritikIslemDenetimi denetim)
    : IRequestHandler<AmbalajTamamlananOlculeriGuncelleCommand, Result<AmbalajTamamlananOlcuGuncellemeSonucDto>>
{
    /// <summary>Kaydın alan hareketlerindeki işlem adı.</summary>
    public const string Islem = "Tamamlanan ölçüler sandıktan güncellendi";

    public Task<Result<AmbalajTamamlananOlcuGuncellemeSonucDto>> Handle(
        AmbalajTamamlananOlculeriGuncelleCommand request,
        CancellationToken cancellationToken) =>
        unitOfWork.ExecuteAtomicAsync(async token =>
        {
            if (currentUser.IslemKullaniciId is not { } kullaniciId)
                return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure("Oturum gereklidir.", 401);

            // İşlem her durumda kritik düzeltmedir: kritik işlem izni (403) ve gerekçe (400) veriden önce denetlenir.
            var gereksinim = new AmbalajIslemGereksinimi();
            AmbalajIslemKurallari.TamamlananOlcuGuncelleme(gereksinim);
            var kapi = await denetim.KapilariDenetleAsync(gereksinim, request.Gerekce, token);
            if (!kapi.IsSuccess)
                return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure(kapi.Error!.Message, kapi.StatusCode);
            var gerekce = request.Gerekce!.Trim();

            var proje = await unitOfWork.GetRepository<Proje>().GetByIdAsync(request.ProjeId);
            if (proje == null)
                return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure("Proje bulunamadı.", 404);

            var kayitlar = unitOfWork.GetRepository<AmbalajUretimKaydi>().Queryable()
                .Where(k => k.ProjeId == request.ProjeId && !k.IptalMi && !k.BagimsizKayitMi && k.AmbalajaDahil &&
                            k.KaynakKayitId != null && k.UretimDurumu == AmbalajUretimDurumu.Tamamlandi)
                .ToList();
            // Doğrulayıcı null'ı 400 ile reddeder; pipeline dışından gelen çağrıda null boş seçim (bütün kayıtlar) sayılır.
            var secim = (request.KayitIdleri ?? []).Distinct().ToList();
            if (secim.Count > 0)
            {
                if (secim.Any(id => kayitlar.All(k => k.Id != id)))
                    return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure(
                        "Seçilen kayıtların tamamı bu projenin üretimi tamamlanmış, kaynak sandığa bağlı kayıtları olmalıdır.", 409);
                kayitlar = kayitlar.Where(k => secim.Contains(k.Id)).ToList();
            }
            if (kayitlar.Count == 0)
                return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure(
                    "Projede ölçüsü sandıktan güncellenecek, üretimi tamamlanmış kaynaklı sandık yok.", 409);
            foreach (var kayit in kayitlar)
            {
                if (!await AmbalajYetkilendirmeYardimcisi.KaynakMudahalesineYetkiliMiAsync(kayit, roller, currentUser, token))
                    return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure(
                        "Kaynak modülden gelen kayda müdahale için Ambalaj Üretim sekmesi yazma yetkisi gereklidir.", 403);
            }

            // Form oluşturmadaki kaynak tazelemesiyle aynı eşleme ve denetimler; yalnız kaynağı değişen kayıtlar.
            var eslesmeler = AmbalajKaynakTazeleme.Eslestir(unitOfWork, kayitlar)
                .Where(AmbalajKaynakTazeleme.KaynakDegerleriniDegistirirMi)
                .ToList();
            if (eslesmeler.Count == 0)
                return DegisiklikYok(request.ProjeId, kayitlar.Count);

            var olcusuEksik = AmbalajKaynakTazeleme.OlcusuEksikSandiklar(eslesmeler);
            if (olcusuEksik.Count > 0)
                return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure(
                    $"{string.Join(", ", olcusuEksik)} numaralı sandığın ölçüleri eksik olduğu için tamamlanan ölçüler " +
                    "güncellenemedi. Önce Sandık Özellikleri'nde ölçüleri tamamlayın; hiçbir sandık değiştirilmedi.", 409);
            var poluSandiklar = AmbalajKaynakTazeleme.PoGecmisliSandiklar(unitOfWork, eslesmeler.Select(x => x.Kayit).ToList());
            if (poluSandiklar.Count > 0)
                return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Failure(
                    $"{string.Join(", ", poluSandiklar)} numaralı sandığın finans kaleminin PO/fatura geçmişi olduğu için " +
                    "tamamlanan ölçüler güncellenemedi; hiçbir sandık değiştirilmedi. Düzeltmeyi Finans'ta yapın.", 409);

            var tazelenenler = await AmbalajKaynakTazeleme.UygulaAsync(unitOfWork, eslesmeler, Islem, kullaniciId, gerekce);
            if (tazelenenler.Count == 0)
                return DegisiklikYok(request.ProjeId, kayitlar.Count);
            foreach (var kayit in tazelenenler)
            {
                kayit.UpdatedDate = TurkeyTime.Now;
                kayit.UpdatedBy = kullaniciId.ToString();
                await AmbalajYasamDongusuYardimcisi.GerceklesmeyiOlcudenSurumleAsync(unitOfWork, kayit, kullaniciId, gerekce);
            }
            await unitOfWork.SaveChangesAsync(token);
            // Finans'ta miktarı/hacmi elle girilmiş kalem aktarımda elle değerini korur: bu sandıkların yeni m³'ü Finans'a
            // yansımaz, kullanıcıya ayrıca bildirilir (ölçü Ambalaj'da yine güncellenir).
            var elleMiktarlilar = AmbalajKaynakTazeleme.FinanstaElleMiktarliSandiklar(unitOfWork, tazelenenler);
            // Finans kalemi yeni adet ve m³'le güncellenir; fiyat snapshot'ı servis tarafından korunur (PO geçmişi yok).
            await finans.UretimKayitlariniAktarAsync(
                tazelenenler.Select(k => AmbalajFinansSenkronizasyonu.ModelOlustur(k, proje)).ToList(), token);
            await denetim.KritikIslemiKaydetAsync(
                gereksinim, tazelenenler, nameof(AmbalajTamamlananOlculeriGuncelleCommand), gerekce, token);

            var numaralar = tazelenenler.Select(k => k.SandikNo).ToList();
            var mesaj = elleMiktarlilar.Count == 0
                ? $"{tazelenenler.Count} sandığın ölçüsü sandıktan güncellendi ve finansa aktarıldı: {string.Join(", ", numaralar)}."
                : $"{tazelenenler.Count} sandığın ölçüsü sandıktan güncellendi: {string.Join(", ", numaralar)}. " +
                  $"{string.Join(", ", elleMiktarlilar)} numaralı sandığın finans kaleminde miktar elle girildiği için m³ Finans'ta " +
                  "güncellenmedi; gerekiyorsa Finans'ta düzeltin.";
            return Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Success(new AmbalajTamamlananOlcuGuncellemeSonucDto(
                request.ProjeId, kayitlar.Count, tazelenenler.Count, numaralar, elleMiktarlilar, mesaj));
        }, cancellationToken);

    private static Result<AmbalajTamamlananOlcuGuncellemeSonucDto> DegisiklikYok(int projeId, int incelenen) =>
        Result<AmbalajTamamlananOlcuGuncellemeSonucDto>.Success(new AmbalajTamamlananOlcuGuncellemeSonucDto(
            projeId, incelenen, 0, [], [],
            "Değişiklik yok: tamamlanan sandıkların ölçüleri sandık kayıtlarıyla aynı."));
}
