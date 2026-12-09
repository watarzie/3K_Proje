using MediatR;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    /// <summary>
    /// Günlük Sandık Takibi (C-22) ve raporu (R-10): gunluk-sandik-takibi R. Tarih <c>yyyy-MM-dd</c> (boşsa bugün), proje
    /// isteğe bağlı; seçili proje ve detaydaki sandık görünür olmalıdır (Y-21). Salt okunur.
    /// </summary>
    [ApiController]
    [Route("api/gunluk-sandik-takibi")]
    public class GunlukSandikTakibiController(IMediator mediator) : ControllerBase
    {
        /// <summary>Kapanan, kalite onayı alan ve şu an bekleyen sandık sayıları.</summary>
        [HttpGet]
        public async Task<ActionResult> Ozet([FromQuery] GunlukSandikTakibiOzetQuery query, CancellationToken cancellationToken) =>
            (await mediator.Send(query, cancellationToken)).ToActionResult();

        /// <summary>Seçilen liste (1 kapanan, 2 onay alan, 3 bekleyen), sayfalı.</summary>
        [HttpGet("sandiklar")]
        public async Task<ActionResult> Sandiklar([FromQuery] GunlukSandikTakibiListeQuery query, CancellationToken cancellationToken) =>
            (await mediator.Send(query, cancellationToken)).ToActionResult();

        /// <summary>Aynı süzgecin raporu (<c>format=pdf|excel</c>).</summary>
        [HttpGet("rapor")]
        public async Task<IActionResult> Rapor([FromQuery] GunlukSandikTakibiRaporQuery query, CancellationToken cancellationToken) =>
            (await mediator.Send(query, cancellationToken)).ToFileResult();

        /// <summary>Sandığın kalite kontrol maddeleri ve sonuçları (salt okunur detay penceresi).</summary>
        [HttpGet("sandik/{sandikId:int}/kalite")]
        public async Task<ActionResult> SandikKalitesi(int sandikId, CancellationToken cancellationToken) =>
            (await mediator.Send(new GetGunlukSandikKaliteDetayiQuery { SandikId = sandikId }, cancellationToken)).ToActionResult();
    }
}
