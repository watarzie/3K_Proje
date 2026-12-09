using MediatR;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class GridController : ControllerBase
    {
        private readonly IMediator _mediator;

        public GridController(IMediator mediator)
        {
            _mediator = mediator;
        }

        /// <summary>
        /// Grid personelinin yeniden sevk ve eksik gelen işlerini proje bazında listeler.
        /// </summary>
        [HttpGet("is-listesi")]
        public async Task<ActionResult> GetIsListesi([FromQuery] GetGridIsListesiQuery query)
        {
            var result = await _mediator.Send(query);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid Sahası: Grid'e gelmiş ürünler (varsayılan Grid'de bekleyenler), proje tipinden bağımsız, sayfalı.
        /// </summary>
        [HttpGet("saha/urunler")]
        public async Task<ActionResult> GetGridSahaUrunleri([FromQuery] GetGridSahaUrunleriQuery query, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(query, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid Sahası: irsaliyesiz (sefersiz, geri alınmamış) sevk kayıtları, en yeni sevk önce, sayfalı; irsaliyeye bağlanır.
        /// </summary>
        [HttpGet("saha/irsaliyesiz-sevkler")]
        public async Task<ActionResult> GetGridSahaIrsaliyesizSevkler(
            [FromQuery] GetGridSahaIrsaliyesizSevklerQuery query, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(query, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid Sahası: Grid personelinin mal kabul kayıtları (canlı ve arşiv hareketleri), sayfalı.
        /// </summary>
        [HttpGet("saha/mal-kabul")]
        public async Task<ActionResult> GetGridMalKabulGecmisi([FromQuery] GetGridMalKabulGecmisiQuery query, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(query, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid ürün listesi — proje bazında tüm ürünler ve durumları.
        /// </summary>
        [HttpGet("{projeId}/urunler")]
        public async Task<ActionResult> GetGridUrunler(
            int projeId,
            [FromQuery] int? sandikId = null,
            [FromQuery] string? sandikNo = null)
        {
            var result = await _mediator.Send(new GetGridUrunlerQuery
            {
                ProjeId = projeId,
                SandikId = sandikId,
                SandikNo = sandikNo
            });
            return result.ToActionResult();
        }

        /// <summary>
        /// Sandığın Grid'den kapatılıp kapatılamayacağı ve nedeni (C-18); Grid ürün ekranındaki "Sandığı kapat" düğmesi için.
        /// </summary>
        [HttpGet("{projeId}/sandiklar/{sandikId}/kapanis-durumu")]
        public async Task<ActionResult> GetSandikKapanisDurumu(int projeId, int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetGridSandikKapanisDurumuQuery
            {
                ProjeId = projeId,
                SandikId = sandikId
            }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Projenin bütün sandıklarının Grid'den kapatılıp kapatılamayacağı ve nedeni (C-18, G-116); Grid sandık görünümündeki
        /// kartların "Sandığı kapat" düğmesi için. Karar tekil kapanış durumu ve kapatma komutuyla aynıdır.
        /// </summary>
        [HttpGet("{projeId}/sandiklar/kapanis-durumlari")]
        public async Task<ActionResult> GetSandikKapanisDurumlari(int projeId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetGridSandikKapanisDurumlariQuery { ProjeId = projeId }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// İçindeki bütün ürünler Grid Kapandı olan sandığı Grid'den kapatır (C-18); 3K'nın normal Kapandı durumudur.
        /// </summary>
        [HttpPost("{projeId}/sandiklar/{sandikId}/kapat")]
        public async Task<ActionResult> SandikKapat(int projeId, int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GridSandikKapatCommand
            {
                ProjeId = projeId,
                SandikId = sandikId
            }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid kalite penceresinin verisi (C-23): sandığın aktif kontrol maddeleri, geçerli sonuçları, geçerli onay ve kalite
        /// durumu; 3K'daki <c>GET api/sandik/{sandikId}/kalite-kontrol</c> ile aynı yanıt.
        /// </summary>
        [HttpGet("{projeId}/sandiklar/{sandikId}/kalite-kontrol")]
        public async Task<ActionResult> GetSandikKaliteKontrol(int projeId, int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetGridSandikKaliteKontrolQuery
            {
                ProjeId = projeId,
                SandikId = sandikId
            }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Grid kalite penceresindeki onay geçmişi (C-23); 3K'daki <c>kalite-onay-gecmisi</c> ile aynı yanıt.</summary>
        [HttpGet("{projeId}/sandiklar/{sandikId}/kalite-onay-gecmisi")]
        public async Task<ActionResult> GetSandikKaliteOnayGecmisi(int projeId, int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetGridSandikKaliteOnayGecmisiQuery
            {
                ProjeId = projeId,
                SandikId = sandikId
            }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid'in kapattığı sandıkta kalite kontrol maddesine sonuç verir ya da sonucu kaldırır (C-23; 3K'daki
        /// <c>POST api/sandik/kalite-maddesi</c> kuralları). Gövde <c>{ maddeTanimId, sonuc?, uygunsuzlukAciklamasi?, gerekce? }</c>;
        /// proje ve sandık rotadan alınır. Yanıt güncel kontrol listesidir.
        /// </summary>
        [HttpPost("{projeId}/sandiklar/{sandikId}/kalite-maddesi")]
        public async Task<ActionResult> SandikKaliteMaddesiIsaretle(int projeId, int sandikId,
            [FromBody] GridSandikKaliteMaddesiIsaretleCommand command, CancellationToken cancellationToken)
        {
            command.ProjeId = projeId;
            command.SandikId = sandikId;
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>Grid'in kapattığı Kapandı sandığa kalite onayı verir (C-23; eksik aktif maddeler işaretlenir).</summary>
        [HttpPost("{projeId}/sandiklar/{sandikId}/kalite-onayla")]
        public async Task<ActionResult> SandikKaliteOnayla(int projeId, int sandikId, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GridSandikKaliteOnaylaCommand
            {
                ProjeId = projeId,
                SandikId = sandikId
            }, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid'in kapattığı sandığın geçerli kalite onayını gerekçeyle kaldırır (C-23). Gövde <c>{ gerekce }</c>; proje ve
        /// sandık rotadan alınır.
        /// </summary>
        [HttpPost("{projeId}/sandiklar/{sandikId}/kalite-onayi-kaldir")]
        public async Task<ActionResult> SandikKaliteOnayiKaldir(int projeId, int sandikId,
            [FromBody] GridSandikKaliteOnayiKaldirCommand command, CancellationToken cancellationToken)
        {
            command.ProjeId = projeId;
            command.SandikId = sandikId;
            var result = await _mediator.Send(command, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid personeli ürün durumunu günceller.
        /// </summary>
        [HttpPut("durum-guncelle")]
        public async Task<ActionResult> DurumGuncelle([FromBody] GridDurumGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid durumunu sıfırlar — ürünü çeki yüklendiğindeki ham durumuna döndürür.
        /// </summary>
        [HttpPut("durum-sifirla")]
        public async Task<ActionResult> DurumSifirla([FromBody] GridDurumSifirlaCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Birden fazla ürünü tek seferde SevkEdildi yapar.
        /// </summary>
        [HttpPost("toplu-sevk")]
        public async Task<ActionResult> TopluSevk([FromBody] GridTopluSevkCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Grid tarafında manuel ürün ekler.
        /// </summary>
        [HttpPost("manuel-urun-ekle")]
        public async Task<ActionResult> ManuelUrunEkle([FromBody] GridManuelUrunEkleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Kalite durumunu günceller (tekli veya toplu).
        /// </summary>
        [HttpPut("kalite-durum")]
        public async Task<ActionResult> KaliteDurumGuncelle([FromBody] KaliteDurumGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Süreç durumunu günceller (tekli veya toplu).
        /// </summary>
        [HttpPut("surec-durum")]
        public async Task<ActionResult> SurecDurumGuncelle([FromBody] SurecDurumGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Seçili ürünleri toplu olarak belirli Grid durumuna getirir (Tam Geldi / Grid Kapandı / İptal).
        /// </summary>
        [HttpPut("toplu-durum-guncelle")]
        public async Task<ActionResult> TopluDurumGuncelle([FromBody] GridTopluDurumGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Seçili ürünlerin Grid durumlarını toplu olarak sıfırlar (geri alır).
        /// </summary>
        [HttpPut("toplu-sifirla")]
        public async Task<ActionResult> TopluSifirla([FromBody] GridTopluSifirlaCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }
    }
}
