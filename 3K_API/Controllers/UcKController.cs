using MediatR;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Features.UcKIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class UcKController : ControllerBase
    {
        private readonly IMediator _mediator;

        public UcKController(IMediator mediator)
        {
            _mediator = mediator;
        }

        [HttpGet("is-listesi")]
        public async Task<ActionResult> GetIsListesi([FromQuery] GetUcKIsListesiQuery query)
        {
            var result = await _mediator.Send(query);
            return result.ToActionResult();
        }

        /// <summary>
        /// 3K Sahası: 3K'da bulunan (karşılanmış, sevk edilmemiş) ürünler, proje tipinden bağımsız, sayfalı.
        /// </summary>
        [HttpGet("saha/urunler")]
        public async Task<ActionResult> GetUcKSahaUrunleri([FromQuery] GetUcKSahaUrunleriQuery query, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(query, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// 3K Sahası: 3K personelinin karşılama kayıtları (canlı ve arşiv hareketleri), sayfalı.
        /// </summary>
        [HttpGet("saha/karsilama")]
        public async Task<ActionResult> GetUcKKarsilamaGecmisi([FromQuery] GetUcKKarsilamaGecmisiQuery query, CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(query, cancellationToken);
            return result.ToActionResult();
        }

        /// <summary>
        /// 3K ürün listesi — proje bazında tüm ürünler ve 3K durumları.
        /// </summary>
        [HttpGet("{projeId}/urunler")]
        public async Task<ActionResult> GetUcKUrunler(
            int projeId,
            [FromQuery] int? sandikId = null,
            [FromQuery] string? sandikNo = null)
        {
            var result = await _mediator.Send(new GetUcKUrunlerQuery
            {
                ProjeId = projeId,
                SandikId = sandikId,
                SandikNo = sandikNo
            });
            return result.ToActionResult();
        }

        /// <summary>
        /// "Projeden Karşılandı" için kaynak projede seçilebilecek ürünler — hedef projenin 3K yazma izniyle.
        /// </summary>
        [HttpGet("{projeId}/projeden-karsilama-kaynaklari")]
        public async Task<ActionResult> GetProjedenKarsilamaKaynaklari(int projeId, [FromQuery] int kaynakProjeId)
        {
            var result = await _mediator.Send(new GetProjedenKarsilamaKaynaklariQuery
            {
                HedefProjeId = projeId,
                KaynakProjeId = kaynakProjeId
            });
            return result.ToActionResult();
        }

        /// <summary>
        /// 3K personeli ürün karşılama durumunu günceller.
        /// </summary>
        [HttpPut("durum-guncelle")]
        public async Task<ActionResult> DurumGuncelle([FromBody] UcKDurumGuncelleCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// 3K karşılama durumunu sıfırlar — ürünü başlangıç (Bekliyor) durumuna döndürür.
        /// </summary>
        [HttpPut("durum-sifirla")]
        public async Task<ActionResult> DurumSifirla([FromBody] UcKDurumSifirlaCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Seçili ürünleri toplu olarak "Sevk Adeti Tam Geldi" olarak işaretler.
        /// </summary>
        [HttpPost("toplu-tam-geldi")]
        public async Task<ActionResult> TopluTamGeldi([FromBody] UcKTopluTamGeldiCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Seçili ürünleri toplu olarak "Tedarikçiden Geldi" olarak işaretler.
        /// </summary>
        [HttpPost("toplu-tedarikci")]
        public async Task<ActionResult> TopluTedarikci([FromBody] UcKTopluTedarikciCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }

        /// <summary>
        /// Seçili ürünlerin 3K durumlarını toplu olarak sıfırlar (geri alır).
        /// </summary>
        [HttpPut("toplu-sifirla")]
        public async Task<ActionResult> TopluSifirla([FromBody] UcKTopluSifirlaCommand command)
        {
            var result = await _mediator.Send(command);
            return result.ToActionResult();
        }
    }
}
