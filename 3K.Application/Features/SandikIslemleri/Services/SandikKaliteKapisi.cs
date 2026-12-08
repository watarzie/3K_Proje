using _3K.Application.Common;
using _3K.Core.Entities;

namespace _3K.Application.Features.SandikIslemleri.Services
{
    /// <summary>
    /// Kalite komutlarının (onay, onay kaldırma, madde sonucu) paylaşılan akışına dışarıdan eklenen sandık kapısı. Kalite
    /// kilidi alınıp sandık yüklendikten sonra, kalite kurallarından önce çağrılır; hata dönerse hiçbir şey yazılmaz ve hata
    /// olduğu gibi döner. 3K uçları kapı vermez; Grid uçları (C-23) "sandık bu projede ve Grid kapattı" kapısını verir.
    /// </summary>
    internal delegate Task<Error?> SandikKaliteKapisi(Sandik sandik, CancellationToken cancellationToken);
}
