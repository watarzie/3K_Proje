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
/// Projenin ambalaja dahil bütün aktif sandıklarını birlikte tamamlar, tamamlanmayı geri alır (A3) ya da üretimdeki
/// plan sandıklarını Planlandı'ya geri alır (A7). Kayda bağlı kurallar (<see cref="AmbalajIslemKurallari"/>) her
/// sandık için değişiklik öncesi hâliyle, aynı transaction içinde değerlendirilir; finans aktarımı değişen bütün
/// sandıklar için tek pakette yapılır. Önce bütün izinler (403) denetlenir; tamamlamada formu olmayan, üretime
/// alınmamış ve ölçüsü eksik, geri almada tamamlanmış ve PO/fatura geçmişli bütün sandıklar tek 409 yanıtında
/// numarası ve grubuyla bildirilir (<see cref="AmbalajProjeTamamlamaEngelleri"/>); bu durumda hiçbir sandık değişmez.
/// </summary>
public sealed class AmbalajProjeUretimDurumuCommandHandler(
    IUnitOfWork unitOfWork,
    ICurrentUserService currentUser,
    IFinansUretimAktarimService finans,
    IRolService roller,
    AmbalajKritikIslemDenetimi denetim)
    : IRequestHandler<AmbalajProjeUretimDurumuCommand, Result<AmbalajProjeUretimDurumuSonucDto>>,
      IRequestHandler<AmbalajProjeUretimiGeriAlCommand, Result<AmbalajProjeUretimDurumuSonucDto>>
{
    /// <summary>Üretimi plana geri almanın (A7) hareket geçmişindeki işlem adı; tekil durum değişikliği de bunu yazar.</summary>
    public const string GeriAlmaIslemi = "Üretim plana geri alındı";

    public Task<Result<AmbalajProjeUretimDurumuSonucDto>> Handle(
        AmbalajProjeUretimDurumuCommand request,
        CancellationToken cancellationToken) =>
        DurumDegistirAsync(request.ProjeId,
            request.Tamamla ? AmbalajUretimDurumu.Tamamlandi : AmbalajUretimDurumu.Uretimde,
            request.Aciklama, nameof(AmbalajProjeUretimDurumuCommand), cancellationToken);

    // Açık arayüz uygulaması: hedef tipli "new()" ile yapılan tamamla/geri al çağrıları belirsizleşmesin.
    Task<Result<AmbalajProjeUretimDurumuSonucDto>> IRequestHandler<AmbalajProjeUretimiGeriAlCommand, Result<AmbalajProjeUretimDurumuSonucDto>>.Handle(
        AmbalajProjeUretimiGeriAlCommand request,
        CancellationToken cancellationToken) =>
        DurumDegistirAsync(request.ProjeId, AmbalajUretimDurumu.Planlandi,
            request.Aciklama, nameof(AmbalajProjeUretimiGeriAlCommand), cancellationToken);

    private Task<Result<AmbalajProjeUretimDurumuSonucDto>> DurumDegistirAsync(
        int projeId,
        AmbalajUretimDurumu hedefDurum,
        string? aciklama,
        string islemTuru,
        CancellationToken cancellationToken) =>
        unitOfWork.ExecuteAtomicAsync(async token =>
        {
            var tamamla = hedefDurum == AmbalajUretimDurumu.Tamamlandi;
            var geriAl = hedefDurum == AmbalajUretimDurumu.Planlandi;
            var repo = unitOfWork.GetRepository<AmbalajUretimKaydi>();
            var kayitlar = repo.Queryable()
                .Where(k => k.ProjeId == projeId && !k.IptalMi && k.AmbalajaDahil)
                .ToList();
            if (kayitlar.Count == 0)
                return Result<AmbalajProjeUretimDurumuSonucDto>.Failure("Projede ambalaja dahil aktif sandık bulunmuyor.", 409);

            var degisecekler = hedefDurum switch
            {
                AmbalajUretimDurumu.Tamamlandi => kayitlar.Where(k => k.UretimDurumu != AmbalajUretimDurumu.Tamamlandi).ToList(),
                AmbalajUretimDurumu.Uretimde => kayitlar.Where(k => k.UretimDurumu == AmbalajUretimDurumu.Tamamlandi).ToList(),
                // A7: plan sandıkları; tamamlanmış olanlar da alınır ki engel olarak listelensin. Özel sandığın üretimi
                // finans aktarımının kendisidir ve Özel Sandıklar'daki "Finanstan geri al" ile yönetilir.
                _ => kayitlar.Where(k => !k.BagimsizKayitMi && k.UretimDurumu != AmbalajUretimDurumu.Planlandi).ToList()
            };
            if (degisecekler.Count == 0)
                return Result<AmbalajProjeUretimDurumuSonucDto>.Failure(hedefDurum switch
                {
                    AmbalajUretimDurumu.Tamamlandi => "Projenin tamamlanacak sandığı yok.",
                    AmbalajUretimDurumu.Uretimde => "Projede geri alınacak tamamlanmış sandık yok.",
                    _ => "Projede plana geri alınacak üretimdeki sandık yok."
                }, 409);

            var degisiklikler = denetim.DegisiklikleriHazirla(degisecekler,
                degisiklik => degisiklik with { HedefDurum = hedefDurum });
            var gereksinim = denetim.Degerlendir(degisiklikler);
            var yetki = await denetim.YetkileriDenetleAsync(gereksinim, token);
            if (!yetki.IsSuccess)
                return Result<AmbalajProjeUretimDurumuSonucDto>.Failure(yetki.Error!.Message, yetki.StatusCode);
            foreach (var kayit in degisecekler)
            {
                if (!await AmbalajYetkilendirmeYardimcisi.KaynakMudahalesineYetkiliMiAsync(kayit, roller, currentUser, token))
                    return Result<AmbalajProjeUretimDurumuSonucDto>.Failure(
                        "Kaynak modülden gelen kayda müdahale için Ambalaj Üretim sekmesi yazma yetkisi gereklidir.", 403);
            }
            if (tamamla || geriAl)
            {
                var engeller = tamamla
                    ? AmbalajProjeTamamlamaEngelleri.Belirle(degisiklikler)
                    : AmbalajProjeTamamlamaEngelleri.GeriAlmaEngelleriniBelirle(degisiklikler);
                if (engeller.Count > 0)
                    return Result<AmbalajProjeUretimDurumuSonucDto>.Failure(
                        tamamla ? AmbalajProjeTamamlamaEngelleri.Mesaj(engeller) : AmbalajProjeTamamlamaEngelleri.GeriAlmaMesaji(engeller),
                        409, engeller);
            }
            var kapi = AmbalajKritikIslemDenetimi.IsKurallariniDenetle(gereksinim, aciklama);
            if (!kapi.IsSuccess)
                return Result<AmbalajProjeUretimDurumuSonucDto>.Failure(kapi.Error!.Message, kapi.StatusCode);

            var kullaniciId = currentUser.IslemKullaniciId ?? 0;
            foreach (var kayit in degisecekler)
            {
                var eski = AmbalajUretimYardimcilari.Snapshot(kayit);
                if (geriAl)
                {
                    // Tekil durum değişikliğiyle aynı alan kuralı (finans kalemi pasifleşir, kaynak kilidi açılır).
                    kayit.UretimiPlanaGeriAl();
                }
                else
                {
                    kayit.UretimDurumu = hedefDurum;
                    if (tamamla)
                    {
                        kayit.UretimTarihi ??= TurkeyTime.Now;
                        kayit.TamamlanmaTarihi ??= TurkeyTime.Now;
                    }
                    else
                    {
                        kayit.TamamlanmaTarihi = null;
                    }
                }
                repo.Update(kayit);
                if (tamamla)
                    await AmbalajYasamDongusuYardimcisi.GerceklesmeyiKaydetAsync(unitOfWork, kayit, kullaniciId);
                await AmbalajUretimYardimcilari.AlanHareketleriniEkleAsync(unitOfWork, kayit, eski,
                    hedefDurum switch
                    {
                        AmbalajUretimDurumu.Tamamlandi => "Proje üretimi toplu tamamlandı",
                        AmbalajUretimDurumu.Uretimde => "Proje üretim tamamlaması geri alındı",
                        _ => GeriAlmaIslemi
                    },
                    kullaniciId, aciklama);
            }
            await unitOfWork.SaveChangesAsync(token);
            var proje = await unitOfWork.GetRepository<Proje>().GetByIdAsync(projeId);
            await finans.UretimKayitlariniAktarAsync(
                degisecekler.Select(k => AmbalajFinansSenkronizasyonu.ModelOlustur(k, proje)).ToList(), token);
            await denetim.KritikIslemiKaydetAsync(gereksinim, degisecekler, islemTuru, aciklama, token);
            return Result<AmbalajProjeUretimDurumuSonucDto>.Success(new AmbalajProjeUretimDurumuSonucDto(
                projeId, degisecekler.Count, AmbalajUretimPolitikasi.ProjeDurumu(kayitlar)));
        }, cancellationToken);
}
