using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;

namespace _3K.Application.Features.SandikIslemleri.Commands
{
    /// <summary>
    /// Kalite kontrol personeli kapalı (Kapandı) sandığı onaylar. Bilgi amaçlıdır, sevki engellemez; onay kuyruğuna
    /// alınmaz. Geçerli onayı olan sandıkta tekrar istek yeni kayıt yazmaz (<c>ZatenOnayliSayisi</c> = 1).
    /// Yetki: <c>sandik-kalite-onayi</c> W ve sandığın gerçek proje tipinin 3K/sandık okuma izni.
    /// </summary>
    public class SandikKaliteOnaylaCommand : IRequest<Result<SandikKaliteOnaySonucDto>>, ISecuredRequest
    {
        public int SandikId { get; set; }
    }

    /// <summary>
    /// Bir projenin seçili sandıklarını tek işlemde onaylar; ya hep ya hiç: seçimde Kapandı olmayan sandık varsa hiçbiri
    /// onaylanmaz ve numaraları <c>issues</c> içinde döner. Zaten geçerli onaylı sandıklar atlanır.
    /// </summary>
    public class TopluSandikKaliteOnaylaCommand : IRequest<Result<SandikKaliteOnaySonucDto>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public List<int> SandikIds { get; set; } = new();
    }

    /// <summary>
    /// Sandığın geçerli kalite onayını gerekçeyle elle kaldırır (aynı izin). Kayıt silinmez; kaldıran, tarih ve gerekçe
    /// saklanır. Sevk edilmiş sandıkta da çalışır.
    /// </summary>
    public class SandikKaliteOnayiKaldirCommand : IRequest<Result>, ISecuredRequest
    {
        public int SandikId { get; set; }
        public string Gerekce { get; set; } = string.Empty;
    }
}
