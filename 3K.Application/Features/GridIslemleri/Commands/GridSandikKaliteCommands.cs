using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Enums;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Grid'den kalite kontrol maddesine sonuç verme ya da sonucu kaldırma (C-23): 3K'daki <see cref="SandikKaliteMaddesiIsaretleCommand"/>
    /// ile aynı kurallar (C-20, C-21; son eksik aktif madde Uygun olunca Kapandı sandıkta onay), yalnız Grid'in kapattığı
    /// sandıkta (değilse 409). İzin <see cref="RequestMenuPermissionResolver"/> kataloğundadır: sandığın gerçek proje tipinin
    /// Grid okuma izni ve <c>grid-sandik-kalite-onayi</c> W; sandık rotadaki projeye ait olmalıdır. Proje ve sandık rotadan
    /// gelir. Yanıt sandığın güncel kontrol listesidir.
    /// </summary>
    public sealed class GridSandikKaliteMaddesiIsaretleCommand : IRequest<Result<SandikKaliteKontrolDto>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int SandikId { get; set; }
        /// <summary>Aktif madde tanımının kimliği (<c>KaliteKontrolMaddeTanimlari</c>).</summary>
        public int MaddeTanimId { get; set; }
        /// <summary>Uygun (1) ya da Uygun değil (2); boşsa maddenin sonucu kaldırılır.</summary>
        public SandikKaliteMaddeSonucu? Sonuc { get; set; }
        /// <summary>Uygun değil sonucunda zorunlu (kırpılır, en fazla 500 karakter); diğer sonuçlarda yok sayılır.</summary>
        public string? UygunsuzlukAciklamasi { get; set; }
        /// <summary>Sonuç kaldırmada gerekçe; sandığın geçerli kalite onayı varsa zorunludur.</summary>
        public string? Gerekce { get; set; }

        /// <summary>Paylaşılan işaretleme akışının girdisi (3K komutuyla aynı alanlar).</summary>
        internal SandikKaliteMaddesiIsaretleCommand IsaretlemeKomutu() => new()
        {
            SandikId = SandikId,
            MaddeTanimId = MaddeTanimId,
            Sonuc = Sonuc,
            UygunsuzlukAciklamasi = UygunsuzlukAciklamasi,
            Gerekce = Gerekce
        };
    }

    /// <summary>
    /// Grid'den kalite onayı ("Onayı tamamla"; C-23): 3K'daki <see cref="SandikKaliteOnaylaCommand"/> ile aynı kurallar
    /// (yalnız Kapandı, kilitsiz ve Uygun değil maddesiz sandık; eksik aktif maddeler işaretlenir), yalnız Grid'in kapattığı
    /// sandıkta (değilse 409). İzin: tipin Grid okuma izni ve <c>grid-sandik-kalite-onayi</c> W.
    /// </summary>
    public sealed class GridSandikKaliteOnaylaCommand : IRequest<Result<SandikKaliteOnaySonucDto>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int SandikId { get; set; }
    }

    /// <summary>
    /// Grid'den kalite onayını gerekçeyle kaldırma (C-23): 3K'daki <see cref="SandikKaliteOnayiKaldirCommand"/> ile aynı
    /// kurallar (gerekçe zorunlu, geçerli maddeler de kapanır, sevkli sandıkta da çalışır), yalnız Grid'in kapattığı sandıkta
    /// (değilse 409). İzin: tipin Grid okuma izni ve <c>grid-sandik-kalite-onayi</c> W.
    /// </summary>
    public sealed class GridSandikKaliteOnayiKaldirCommand : IRequest<Result>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int SandikId { get; set; }
        public string Gerekce { get; set; } = string.Empty;
    }
}
