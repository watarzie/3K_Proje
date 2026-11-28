using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    /// <summary>
    /// Grid seferleri (Grid → 3K taşıması; grid-seferleri: R liste ve detay, W aç, düzenle, yola çıktı, iptal ve sefer
    /// penceresinin seçenekleri). Açık sefer listesi sevk penceresi içindir ve Grid modüllerinin W'siyle de açılır. Detaydaki
    /// kayıtlar kullanıcının Grid R'si olan proje tipleriyle sınırlıdır. Silme ucu yoktur; onaya bağlanmaz.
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

        /// <summary>Yüklenmekte olan seferler (sevk penceresindeki seçim listesi).</summary>
        [HttpGet("acik")]
        public async Task<ActionResult> Acik(CancellationToken ct) =>
            (await mediator.Send(new AcikGridSeferleriQuery(), ct)).ToActionResult();

        /// <summary>Sefer penceresinin seçenekleri: aktif araçlar, aktif ve kimliği kayıtlı şoförler.</summary>
        [HttpGet("secenekler")]
        public async Task<ActionResult> Secenekler(CancellationToken ct) =>
            (await mediator.Send(new GridSeferSecenekleriQuery(), ct)).ToActionResult();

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

        /// <summary>İptal; yalnız etkin kaydı yokken, gerekçeyle.</summary>
        [HttpPost("{id:int}/iptal")]
        public async Task<ActionResult> Iptal(int id, [FromBody] GridSeferIptalCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }
    }
}
