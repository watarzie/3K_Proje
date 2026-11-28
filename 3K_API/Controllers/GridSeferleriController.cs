using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    /// <summary>
    /// Grid seferleri (Grid → 3K taşıması; grid-seferleri: R liste, detay, sefer raporu ve dönem raporu; W aç, düzenle, yola
    /// çıktı, iptal, sefer penceresinin seçenekleri ve sefersiz kayıt bağlama). İrsaliye PDF'i şoförün TC kimlik numarasını
    /// içerdiği için ayrıca grid-sefer-irsaliye R ister. Açık sefer listesi sevk penceresi içindir ve Grid modüllerinin W'siyle
    /// de açılır. Detaydaki kayıtlar kullanıcının Grid R'si olan proje tipleriyle sınırlıdır. Silme ucu yoktur; onaya bağlanmaz.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("api/grid-seferleri")]
    public sealed class GridSeferleriController(IMediator mediator) : ControllerBase
    {
        /// <summary>Seferler, en yeni önce ve sayfalı.</summary>
        [HttpGet]
        public async Task<ActionResult> Liste([FromQuery] GridSeferleriQuery query, CancellationToken ct) =>
            (await mediator.Send(query, ct)).ToActionResult();

        /// <summary>Sevk penceresindeki seçim listesi: yüklenmekte olan seferler, sonra son 30 günde yola çıkmış seferler.</summary>
        [HttpGet("acik")]
        public async Task<ActionResult> Acik(CancellationToken ct) =>
            (await mediator.Send(new AcikGridSeferleriQuery(), ct)).ToActionResult();

        /// <summary>Sefer penceresinin seçenekleri: aktif araçlar, aktif ve kimliği kayıtlı şoförler.</summary>
        [HttpGet("secenekler")]
        public async Task<ActionResult> Secenekler(CancellationToken ct) =>
            (await mediator.Send(new GridSeferSecenekleriQuery(), ct)).ToActionResult();

        /// <summary>Dönem raporu; format "pdf" veya "excel", liste süzgeçleriyle (durum, baslangic, bitis, arama), en çok 1000 sefer.</summary>
        [HttpGet("rapor/{format}")]
        public async Task<IActionResult> DonemRaporu(string format, [FromQuery] GridSeferDonemRaporuQuery query, CancellationToken ct)
        {
            query.Format = format;
            return (await mediator.Send(query, ct)).ToFileResult();
        }

        /// <summary>Sefer detayı; kayıtlar kullanıcının Grid R'si olan proje tipleriyle sınırlı.</summary>
        [HttpGet("{id:int}")]
        public async Task<ActionResult> Detay(int id, CancellationToken ct) =>
            (await mediator.Send(new GridSeferDetayQuery { Id = id }, ct)).ToActionResult();

        /// <summary>Yeni sefer (Yükleniyor).</summary>
        [HttpPost]
        public async Task<ActionResult> Olustur([FromBody] GridSeferOlusturCommand command, CancellationToken ct) =>
            (await mediator.Send(command, ct)).ToActionResult();

        /// <summary>Düzenleme; yalnız Yükleniyor iken, sürüm uyuşmazlığında 409.</summary>
        [HttpPut("{id:int}")]
        public async Task<ActionResult> Guncelle(int id, [FromBody] GridSeferGuncelleCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>Yola çıktı; en az bir yolda kaydı olmalı, gövdedeki yük (kalem, miktar) seferinkiyle aynı olmalı; geri alınmaz.</summary>
        [HttpPost("{id:int}/yola-cikti")]
        public async Task<ActionResult> YolaCikti(int id, [FromBody] GridSeferYolaCiktiCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>İrsaliye PDF'i (yalnız yola çıkmış sefer; şoförün TC kimlik numarasını içerir).</summary>
        [HttpGet("{id:int}/irsaliye")]
        public async Task<IActionResult> Irsaliye(int id, CancellationToken ct)
        {
            // Belge kişisel veri (tam TC) içerir: tarayıcı ve ara katmanlar saklamasın.
            Response.Headers.CacheControl = "no-store";
            return (await mediator.Send(new GridSeferIrsaliyeQuery { Id = id }, ct)).ToFileResult();
        }

        /// <summary>Sefer raporu PDF'i (her durumda, TC'siz).</summary>
        [HttpGet("{id:int}/rapor")]
        public async Task<IActionResult> Rapor(int id, CancellationToken ct) =>
            (await mediator.Send(new GridSeferRaporuQuery { Id = id }, ct)).ToFileResult();

        /// <summary>Sefere bağlanabilecek sefersiz sevk kayıtları (sayfalı arama).</summary>
        [HttpGet("{id:int}/baglanabilir-kayitlar")]
        public async Task<ActionResult> BaglanabilirKayitlar(int id, [FromQuery] GridSeferBaglanabilirKayitlarQuery query, CancellationToken ct)
        {
            query.Id = id;
            return (await mediator.Send(query, ct)).ToActionResult();
        }

        /// <summary>Sefersiz sevk kayıtlarını sefere bağlar (hepsi ya da hiçbiri; en çok 200).</summary>
        [HttpPost("{id:int}/kayit-bagla")]
        public async Task<ActionResult> KayitBagla(int id, [FromBody] GridSeferKayitBaglaCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>İptal; yalnız etkin kaydı yokken, gerekçeyle.</summary>
        [HttpPost("{id:int}/iptal")]
        public async Task<ActionResult> Iptal(int id, [FromBody] GridSeferIptalCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }
    }
}
