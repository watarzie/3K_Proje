using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.GridNakliyeIslemleri.Commands;
using _3K.Application.Features.GridNakliyeIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    /// <summary>
    /// Şirketin kendi araç tanımları (arac-sofor-tanimlari: R liste, W ekleme, güncelleme ve pasife alma). Silme ucu
    /// yoktur.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("api/araclar")]
    public sealed class AraclarController(IMediator mediator) : ControllerBase
    {
        /// <summary>Araçlar, plakaya göre sıralı ve sayfalı.</summary>
        [HttpGet]
        public async Task<ActionResult> Liste([FromQuery] AraclarQuery query, CancellationToken ct) =>
            (await mediator.Send(query, ct)).ToActionResult();

        /// <summary>Yeni araç; aynı normalize plakayla araç varsa 409.</summary>
        [HttpPost]
        public async Task<ActionResult> Ekle([FromBody] AracEkleCommand command, CancellationToken ct) =>
            (await mediator.Send(command, ct)).ToActionResult();

        /// <summary>Güncelleme ve pasife alma; kayıt arada değiştiyse ya da plaka başka araca aitse 409.</summary>
        [HttpPut("{id:int}")]
        public async Task<ActionResult> Guncelle(int id, [FromBody] AracGuncelleCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }
    }
}
