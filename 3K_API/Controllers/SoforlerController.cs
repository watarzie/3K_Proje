using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.GridNakliyeIslemleri.Commands;
using _3K.Application.Features.GridNakliyeIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    /// <summary>
    /// Şirketin şoför tanımları (arac-sofor-tanimlari: R liste; W ekleme, güncelleme, pasife alma ve pasif şoförün kimlik
    /// bilgisini silme). TC kimlik numarası yazılır, geri okunmaz: yanıtlarda yalnız maskesi vardır. Silme ucu yoktur.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("api/soforler")]
    public sealed class SoforlerController(IMediator mediator) : ControllerBase
    {
        /// <summary>Şoförler, ad soyada göre sıralı ve sayfalı; arama yalnız ad soyadda.</summary>
        [HttpGet]
        public async Task<ActionResult> Liste([FromQuery] SoforlerQuery query, CancellationToken ct) =>
            (await mediator.Send(query, ct)).ToActionResult();

        /// <summary>Yeni şoför; aynı TC kimlik numarasıyla şoför varsa 409.</summary>
        [HttpPost]
        public async Task<ActionResult> Ekle([FromBody] SoforEkleCommand command, CancellationToken ct) =>
            (await mediator.Send(command, ct)).ToActionResult();

        /// <summary>Güncelleme ve pasife alma; TC kimlik numarası boşsa kimlik değişmez.</summary>
        [HttpPut("{id:int}")]
        public async Task<ActionResult> Guncelle(int id, [FromBody] SoforGuncelleCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>Pasif şoförün kimlik bilgisini siler; şoför aktifse 409.</summary>
        [HttpPost("{id:int}/kimlik-sil")]
        public async Task<ActionResult> KimlikSil(int id, [FromBody] SoforKimlikSilCommand command, CancellationToken ct)
        {
            command.Id = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }
    }
}
