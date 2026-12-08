using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.Services
{
    /// <summary>
    /// Grid'den kalite işlemlerinin kapısı (C-23): sandık istekteki projeye ait olmalı (değilse 404; yetki çözümleyicisi de
    /// reddeder) ve sandığı Grid kapatmış olmalı (<see cref="SandikGridKapanisKurali.GridKapattiMi(Sandik, IEnumerable{SandikDurumOlayi})"/>;
    /// değilse 409). Kalite komutlarının paylaşılan akışına (<see cref="SandikKaliteKapisi"/>) verilir; kalite kilidi altında,
    /// kalite kurallarından önce çalışır. Olaylar izlenmeden okunur.
    /// </summary>
    internal static class GridSandikKaliteKapisi
    {
        public static SandikKaliteKapisi Kur(IUnitOfWork unitOfWork, int projeId) => async (sandik, _) =>
        {
            // Başka projenin sandığı bu projede yokmuş gibi davranır (Grid'den kapatmayla aynı).
            if (sandik.ProjeId != projeId)
                return new Error("Sandık bulunamadı.", 404);
            var gridOlaylari = await unitOfWork.GetRepository<SandikDurumOlayi>().FindAsync(o =>
                o.SandikId == sandik.Id && o.Tur == SandikDurumOlayTuru.Kapandi && o.Kaynak == SandikDurumOlayKaynagi.Grid);
            return SandikGridKapanisKurali.GridKapattiMi(sandik, gridOlaylari)
                ? null
                : new Error(SandikGridKapanisKurali.GridKapatmadiMesaji, 409);
        };
    }
}
