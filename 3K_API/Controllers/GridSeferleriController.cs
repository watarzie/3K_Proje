using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    /// <summary>
    /// Grid seferleri (Grid → 3K taşıması; Faz 5: sefer = irsaliye, yalnız Grid Sahası'ndan irsaliye oluşturulunca açılır).
    /// grid-seferleri: R liste, detay, irsaliye kalemleri Excel'i, sefer raporu ve dönem raporu; W düzenle, iptal, irsaliye
    /// penceresinin seçenekleri ve mevcut irsaliyeye ek seçenekleri. İrsaliye oluşturma ve mevcut irsaliyeye ek ayrıca her
    /// satırın proje tipinin Grid W'sini ister. İrsaliye PDF'i şoförün TC kimlik numarasını içerdiği için ayrıca
    /// grid-sefer-irsaliye R ister. Detaydaki kayıtlar kullanıcının Grid R'si olan proje tipleriyle sınırlıdır. Silme ucu
    /// yoktur; onaya bağlanmaz.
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

        /// <summary>İrsaliye ve düzenleme pencerelerinin seçenekleri: aktif araçlar, aktif ve kimliği kayıtlı şoförler.</summary>
        [HttpGet("secenekler")]
        public async Task<ActionResult> Secenekler(CancellationToken ct) =>
            (await mediator.Send(new GridSeferSecenekleriQuery(), ct)).ToActionResult();

        /// <summary>"Mevcut irsaliyeye ekle" seçenekleri: çıkışı son 30 gün içindeki yola çıkmış seferler.</summary>
        [HttpGet("eklenebilir")]
        public async Task<ActionResult> Eklenebilir(CancellationToken ct) =>
            (await mediator.Send(new EklenebilirGridSeferleriQuery(), ct)).ToActionResult();

        /// <summary>
        /// Grid Sahası'ndan irsaliye oluşturur (sefer = irsaliye): seçilen ürünler Grid sevk kurallarıyla sevk edilir,
        /// irsaliyesiz kayıtlar bağlanır; hepsi ya da hiçbiri; tekrar anahtarıyla.
        /// </summary>
        [HttpPost("irsaliye")]
        public async Task<ActionResult> IrsaliyeOlustur([FromBody] GridIrsaliyeOlusturCommand command, CancellationToken ct) =>
            (await mediator.Send(command, ct)).ToActionResult();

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

        /// <summary>Düzenleme (araç, şoför, açıklama); yola çıkmış seferde revizyon artar; sürüm uyuşmazlığında 409.</summary>
        [HttpPut("{id:int}")]
        public async Task<ActionResult> Guncelle(int id, [FromBody] GridSeferGuncelleCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>Kesilmiş irsaliyeye ek (30 gün içinde; revizyon bir artar); hepsi ya da hiçbiri; tekrar anahtarıyla.</summary>
        [HttpPost("{id:int}/irsaliyeye-ekle")]
        public async Task<ActionResult> IrsaliyeyeEkle(int id, [FromBody] GridIrsaliyeyeEkleCommand command, CancellationToken ct)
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

        /// <summary>İrsaliye kalemleri Excel'i (şablonla); revizyon boşsa tüm kalemler, doluysa yalnız o revizyonun ekleri.</summary>
        [HttpGet("{id:int}/irsaliye-excel")]
        public async Task<IActionResult> IrsaliyeExcel(int id, [FromQuery] int? revizyon, CancellationToken ct) =>
            (await mediator.Send(new GridIrsaliyeExcelQuery { Id = id, Revizyon = revizyon }, ct)).ToFileResult();

        /// <summary>Sefer raporu PDF'i (her durumda, TC'siz).</summary>
        [HttpGet("{id:int}/rapor")]
        public async Task<IActionResult> Rapor(int id, CancellationToken ct) =>
            (await mediator.Send(new GridSeferRaporuQuery { Id = id }, ct)).ToFileResult();

        /// <summary>İptal; yalnız etkin kaydı yokken, gerekçeyle.</summary>
        [HttpPost("{id:int}/iptal")]
        public async Task<ActionResult> Iptal(int id, [FromBody] GridSeferIptalCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }
    }
}
