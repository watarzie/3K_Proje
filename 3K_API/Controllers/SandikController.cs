using MediatR;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.CekiIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SandikController : ControllerBase
    {
        private readonly IMediator _mediator;

        public SandikController(IMediator mediator)
        {
            _mediator = mediator;
        }

        [HttpGet("{projeId}/sandiklar")]
        public async Task<ActionResult> GetProjeSandiklari(int projeId)
        {
            var result = await _mediator.Send(new GetProjeSandiklariQuery { ProjeId = projeId });
            return result.ToActionResult();
        }

        [HttpGet("{sandikId}/icerik")]
        public async Task<ActionResult> GetSandikIcerik(int sandikId)
        {
            var result = await _mediator.Send(new GetSandikIcerikQuery { SandikId = sandikId });
            return result.ToActionResult();
        }

        [HttpPut("urun-guncelle")]
        public async Task<ActionResult> UrunGuncelle([FromBody] UrunGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        [HttpPut("ozellik-guncelle")]
        public async Task<ActionResult> OzellikGuncelle([FromBody] SandikOzellikGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        [HttpPut("icerik-bilgisi-guncelle")]
        public async Task<ActionResult> IcerikBilgisiGuncelle([FromBody] SandikIcerikBilgisiGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        [HttpPut("ceki-satiri-guncelle")]
        public async Task<ActionResult> CekiSatiriGuncelle([FromBody] CekiSatiriAnaVeriGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        [HttpPost("ceki-satirlari-sil")]
        public async Task<ActionResult> CekiSatirlariSil([FromBody] CekiSatirlariSilCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        [HttpPost("manuel-ekle")]
        public async Task<ActionResult> ManuelUrunEkle([FromBody] ManuelUrunEkleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Projeye yeni boş sandık ekler — çeki dışı ek sandık ihtiyacı için.
        /// </summary>
        [HttpPost("ekle")]
        public async Task<ActionResult> SandikEkle([FromBody] SandikEkleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Sandık Bölme/Taşıma: Bir sandıktaki ürünlerin bir kısmını başka sandığa taşır.
        /// Örn: 2 nolu sandıktaki 4 ürünün 2'si, 67 nolu sandığa aktarılır.
        /// </summary>
        [HttpPost("urun-tasi")]
        public async Task<ActionResult> SandikUrunTasi([FromBody] SandikUrunTasiCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }
        /// <summary>
        /// Sandığı manuel kapatır. Eksik veya hatalı ürün varsa forceClose=false durumunda uyarı döner.
        /// Yetki kontrolü aktif menü bağlamı ve RolYetkileri üzerinden yapılır.
        /// </summary>
        [HttpPost("kapat")]
        public async Task<ActionResult> SandikKapat([FromBody] SandikKapatCommand command)
        {
            var result = await _mediator.Send(command);
            return Ok(result);
        }

        /// <summary>
        /// Seçilen birden çok sandığı toplu olarak Hazır (Kapandı) durumuna getirir.
        /// Eksik/hatalı ürün vb. detaylı log döner.
        /// </summary>
        [HttpPost("toplu-kapat")]
        public async Task<ActionResult> TopluSandikKapat([FromBody] TopluSandikKapatCommand command)
        {
            var result = await _mediator.Send(command);
            return Ok(result);
        }

        [HttpPut("lokasyon-guncelle")]
        public async Task<ActionResult> LokasyonGuncelle([FromBody] SandikLokasyonGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Saha/Yedek projelerinde çeki olmadan doğrudan sandığa malzeme ekler.
        /// </summary>
        [HttpPost("saha-yedek-malzeme-ekle")]
        public async Task<ActionResult> SahaYedekMalzemeEkle([FromBody] SahaYedekMalzemeEkleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Normal projelerdeki kalan > 0 olan ürünleri listeler (Saha/Yedek sandığa ekleme için).
        /// </summary>
        [HttpGet("eksik-urunler-by-proje/{projeId}")]
        public async Task<ActionResult> GetEksikUrunlerByProje(int projeId)
        {
            var result = await _mediator.Send(new _3K.Application.Features.SandikIslemleri.Queries.GetEksikUrunlerByProjeQuery { ProjeId = projeId });
            return result.ToActionResult();
        }

        [HttpPost("urunleri-toplu-tasi")]
        public async Task<ActionResult> SandikUrunleriTopluTasi(
            [FromBody] SandikUrunleriTopluTasiCommand command,
            CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Yanlışlıkla sevk edilen sandığın kilidini açar ve sevk öncesi durumuna döndürür.
        /// </summary>
        [HttpPost("kilidi-ac")]
        public async Task<ActionResult> SandikKilidiAc([FromBody] SandikKilidiAcCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Sevkiyat kaydı korunarak açılan sandığın düzeltme modunu kapatır.
        /// Yeni sevkiyat oluşturmaz, mevcut sevkiyat geçmişini değiştirmez.
        /// </summary>
        /// <summary>
        /// Projede sevk sonrası düzeltmeye açık bütün sandıkların düzeltmesini tek işlemde tamamlar.
        /// </summary>
        [HttpPost("sevkiyat-duzeltme-toplu-tamamla")]
        public async Task<ActionResult> SandikSevkiyatDuzeltmeTopluTamamla([FromBody] SandikSevkiyatDuzeltmeTopluTamamlaCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>Kapalı sandığa kalite onayı verir (bilgi amaçlı; sevki engellemez, onay kuyruğuna alınmaz).</summary>
        [HttpPost("kalite-onayla")]
        public async Task<ActionResult> KaliteOnayla([FromBody] SandikKaliteOnaylaCommand command, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Projenin seçili kapalı sandıklarını ya hep ya hiç onaylar; zaten onaylı olanlar atlanır.</summary>
        [HttpPost("toplu-kalite-onayla")]
        public async Task<ActionResult> TopluKaliteOnayla([FromBody] TopluSandikKaliteOnaylaCommand command, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Sandığın geçerli kalite onayını gerekçeyle kaldırır.</summary>
        [HttpPost("kalite-onayi-kaldir")]
        public async Task<ActionResult> KaliteOnayiKaldir([FromBody] SandikKaliteOnayiKaldirCommand command, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Sandığın kalite onayı geçmişi: onaylayan, tarih, kaldıran, kaldırma türü/gerekçesi ve kaydın bugünkü durumu
        /// (en yeni önce, en fazla 200 kayıt).
        /// </summary>
        [HttpGet("{sandikId}/kalite-onay-gecmisi")]
        public async Task<ActionResult> GetKaliteOnayGecmisi(int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetSandikKaliteOnayGecmisiQuery { SandikId = sandikId }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Sandığın kalite kontrol maddeleri (C-20): aktif maddeler, geçerli işaretleri ve geçerli kalite onayı.</summary>
        [HttpGet("{sandikId}/kalite-kontrol")]
        public async Task<ActionResult> GetKaliteKontrol(int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetSandikKaliteKontrolQuery { SandikId = sandikId }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Kalite kontrol maddesine sonuç verir (<c>sonuc</c> 1 Uygun / 2 Uygun değil + uygunsuzluk açıklaması) ya da sonucu
        /// kaldırır (<c>sonuc</c> boş); son eksik aktif madde Uygun olunca Kapandı sandıkta onay verilir, onaylı sandıkta
        /// Uygun değil ya da sonucu kaldırmak onayı kaldırır. Yanıt güncel kontrol listesidir.
        /// </summary>
        [HttpPost("kalite-maddesi")]
        public async Task<ActionResult> KaliteMaddesiIsaretle([FromBody] SandikKaliteMaddesiIsaretleCommand command,
            CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Aktif kalite kontrol maddesi tanımları, sıra sırasıyla (bütün proje tipleri için ortak liste).</summary>
        [HttpGet("kalite-madde-tanimlari")]
        public async Task<ActionResult> GetKaliteMaddeTanimlari(CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetKaliteMaddeTanimlariQuery(), cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Listenin sonuna kalite kontrol maddesi ekler; yanıt güncel aktif listedir.</summary>
        [HttpPost("kalite-madde-tanimlari")]
        public async Task<ActionResult> KaliteMaddeTanimiEkle([FromBody] KaliteMaddeTanimiEkleCommand command,
            CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Aktif listenin yeni sırası (bütün aktif tanım kimlikleri birer kez); yanıt güncel aktif listedir.</summary>
        [HttpPut("kalite-madde-tanimlari/sira")]
        public async Task<ActionResult> KaliteMaddeTanimlariSirala([FromBody] KaliteMaddeTanimlariSiralaCommand command,
            CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Kalite kontrol maddesinin başlığını ve açıklamasını değiştirir; yanıt güncel aktif listedir.</summary>
        [HttpPut("kalite-madde-tanimlari/{id:int}")]
        public async Task<ActionResult> KaliteMaddeTanimiGuncelle(int id, [FromBody] KaliteMaddeTanimiGuncelleCommand command,
            CancellationToken cancellationToken)
        {
            command.Id = id;
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Kalite kontrol maddesini listeden kaldırır (pasifleştirir; işaret geçmişi kalır, hiçbir sandık değişmez). Yanıt
        /// güncel aktif listedir.
        /// </summary>
        [HttpDelete("kalite-madde-tanimlari/{id:int}")]
        public async Task<ActionResult> KaliteMaddeTanimiKaldir(int id, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new KaliteMaddeTanimiKaldirCommand { Id = id }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Sandığın malzeme listesi (C-19): satırlar, düzenlenebilirlik ve nedeni, kaydetmede gönderilecek sürüm.</summary>
        [HttpGet("{sandikId}/malzemeler")]
        public async Task<ActionResult> GetMalzemeler(int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetSandikMalzemeleriQuery { SandikId = sandikId }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Sandığın bütün malzeme listesini kaydeder (ekle/güncelle/sil); sürüm güncel değilse 409.</summary>
        [HttpPut("{sandikId}/malzemeler")]
        public async Task<ActionResult> MalzemeleriKaydet(int sandikId, [FromBody] SandikMalzemeleriKaydetCommand command,
            CancellationToken cancellationToken)
        {
            command.SandikId = sandikId;
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Daha önce girilmiş malzeme adları (en sık kullanılan önce, en fazla 20); yazım birliği için öneri.</summary>
        [HttpGet("malzeme-adlari")]
        public async Task<ActionResult> GetMalzemeAdlari([FromQuery] string? arama, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetSandikMalzemeAdlariQuery { Arama = arama }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Sandığın açılış/kapanış zaman çizelgesi (en yeniden eskiye).</summary>
        [HttpGet("{sandikId}/durum-gecmisi")]
        public async Task<ActionResult> GetDurumGecmisi(int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetSandikDurumGecmisiQuery { SandikId = sandikId }, cancellationToken);
            return result.ToActionResult();
        }

        [HttpGet("{sandikId}/sevk-sonrasi-duzeltme")]
        public async Task<ActionResult> GetSevkSonrasiDuzeltme(int sandikId)
        {
            var result = await _mediator.Send(new GetSandikDuzeltmeDurumuQuery { SandikId = sandikId });
            return result.ToActionResult();
        }

        [HttpPost("sevkiyat-duzeltme-tamamla")]
        public async Task<ActionResult> SandikSevkiyatDuzeltmeTamamla([FromBody] SandikSevkiyatDuzeltmeTamamlaCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Manuel eklenen ürünü siler.
        /// Normal projeler: cekiSatiriId ile, Saha/Yedek: sandikIcerikId ile.
        /// </summary>
        [HttpDelete("manuel-urun-sil")]
        public async Task<ActionResult> ManuelUrunSil([FromQuery] int projeId, [FromQuery] int? cekiSatiriId = null, [FromQuery] int? sandikIcerikId = null)
        {
            var result = await _mediator.Send(new ManuelUrunSilCommand
            {
                CekiSatiriId = cekiSatiriId,
                SandikIcerikId = sandikIcerikId,
                ProjeId = projeId
            });
            return result.ToActionResult();
        }

        /// <summary>
        /// Boş sandığı veya sadece işlem görmemiş manuel ürün içeren manuel sandığı siler.
        /// </summary>
        [HttpDelete("sil")]
        public async Task<ActionResult> SandikSil([FromQuery] int sandikId, [FromQuery] int projeId)
        {
            var result = await _mediator.Send(new SandikSilCommand { SandikId = sandikId, ProjeId = projeId });
            return result.ToActionResult();
        }
    }
}
