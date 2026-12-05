using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.BildirimIslemleri.Events;
using _3K.Application.Features.CekiIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.CekiIslemleri.Commands
{
    public class CekiYukleCommandHandler : IRequestHandler<CekiYukleCommand, Result<CekiYuklemeResultDto>>
    {
        private readonly ICekiYuklemeService _cekiYukleme;
        private readonly ICekiSorguService _cekiSorgu;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IPublisher _publisher;

        public CekiYukleCommandHandler(
            ICekiYuklemeService cekiYukleme,
            ICekiSorguService cekiSorgu,
            IUnitOfWork unitOfWork,
            IPublisher publisher)
        {
            _cekiYukleme = cekiYukleme;
            _cekiSorgu = cekiSorgu;
            _unitOfWork = unitOfWork;
            _publisher = publisher;
        }

        public async Task<Result<CekiYuklemeResultDto>> Handle(CekiYukleCommand request, CancellationToken cancellationToken)
        {
            var yukleme = await _cekiYukleme.CekiYukleAsync(request.ExcelDosya, request.DosyaAdi, cancellationToken);
            var ceki = yukleme.Ceki;

            var satirlar = await _cekiSorgu.GetCekiSatirlariAsync(ceki.Id);
            var satirList = satirlar.ToList();
            var benzersizSandikSayisi = satirList.Select(s => s.CekideGecenSandikNo).Distinct().Count();
            var proje = await _unitOfWork.GetRepository<Proje>().GetByIdAsync(ceki.ProjeId);
            var projeNo = proje?.ProjeNo ?? ceki.ProjeId.ToString();

            var mesaj = $"{satirList.Count} ürün satırı okundu, {benzersizSandikSayisi} benzersiz sandık oluşturuldu.";
            // Müdürsüz yükleme hata değildir (K-065); çekide ad yoksa ya da ad tek bir kullanıcıyla eşleşmediyse kullanıcı
            // bilgilendirilir (müdür sonradan proje listesinden atanır).
            if (CekiYuklemeSonucu.DurumMesaji(yukleme.ProjeMuduruDurumu) is { } mudurMesaji)
                mesaj += " " + mudurMesaji;

            var sonuc = new CekiYuklemeResultDto
            {
                CekiId = ceki.Id,
                ProjeId = ceki.ProjeId,
                ProjeNo = projeNo,
                SatirSayisi = satirList.Count,
                SandikSayisi = benzersizSandikSayisi,
                ProjeMuduruAdi = yukleme.ProjeMuduruAdi,
                ProjeMuduruKullaniciAdSoyad = yukleme.ProjeMuduruKullaniciAdSoyad,
                ProjeMuduruDurumu = yukleme.ProjeMuduruDurumu,
                Mesaj = mesaj
            };

            await _publisher.Publish(new CekiDosyasiYuklendiEvent(
                ceki.Id,
                ceki.ProjeId,
                projeNo,
                request.DosyaAdi,
                request.KullaniciId,
                RevizyonMu: false,
                SatirSayisi: satirList.Count,
                SandikSayisi: benzersizSandikSayisi), CancellationToken.None);

            return Result<CekiYuklemeResultDto>.Success(sonuc);
        }
    }
}
