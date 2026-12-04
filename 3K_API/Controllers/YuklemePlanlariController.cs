using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using _3K.Application.Features.YuklemePlanlamaIslemleri.Commands;
using _3K.Application.Features.YuklemePlanlamaIslemleri.Queries;
using _3K.Core.Models;
using _3K_API.Extensions;

namespace _3K_API.Controllers
{
    /// <summary>Yükleme planları (yukleme-planlari: R görüntüleme, W oluşturma ve kaydetme).</summary>
    [Authorize]
    [ApiController]
    [Route("api/yukleme-planlari")]
    public sealed class YuklemePlanlariController(IMediator mediator) : ControllerBase
    {
        // Excel yük dosyası ekipman kitaplığıyla aynı sınırdadır: dosya (10 MB) ve form başlıkları kadar; daha büyüğü
        // tamponlanmadan reddedilir.
        private const long DosyaGovdeSiniri = EkipmanKitapligiKurali.DosyaEnFazlaBayt + 1024 * 1024;

        /// <summary>Taşıma aileleri, yük türleri ve lokasyonlar.</summary>
        [HttpGet("tanimlar")]
        public async Task<ActionResult> Tanimlar(CancellationToken ct) =>
            (await mediator.Send(new YuklemePlaniTanimlariQuery(), ct)).ToActionResult();

        /// <summary>Plana eklenebilecek projeler, sayfalı.</summary>
        [HttpGet("proje-adaylari")]
        public async Task<ActionResult> ProjeAdaylari([FromQuery] PlanProjeAdaylariQuery query, CancellationToken ct) =>
            (await mediator.Send(query, ct)).ToActionResult();

        /// <summary>Planlar, en son kaydedilen önce, sayfalı.</summary>
        [HttpGet]
        public async Task<ActionResult> Listele([FromQuery] YuklemePlanlariQuery query, CancellationToken ct) =>
            (await mediator.Send(query, ct)).ToActionResult();

        /// <summary>Planın son revizyonu, yük listesi ve kaynak farkları.</summary>
        [HttpGet("{id:int}")]
        public async Task<ActionResult> Getir(int id, CancellationToken ct) =>
            (await mediator.Send(new YuklemePlaniGetirQuery { PlanId = id }, ct)).ToActionResult();

        /// <summary>Yeni plan ve ilk revizyonu.</summary>
        [HttpPost]
        public async Task<ActionResult> Olustur([FromBody] YuklemePlaniOlusturCommand command, CancellationToken ct) =>
            (await mediator.Send(command, ct)).ToActionResult();

        /// <summary>Yeni revizyon olarak kaydeder; arada başka biri kaydettiyse 409.</summary>
        [HttpPut("{id:int}")]
        public async Task<ActionResult> Kaydet(int id, [FromBody] YuklemePlaniKaydetCommand command, CancellationToken ct)
        {
            command.PlanId = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>Elle yerleşimi kaydetmeden denetler (anlık kontrol).</summary>
        [HttpPost("{id:int}/yerlesim/denetle")]
        public async Task<ActionResult> ElleDenetle(int id, [FromBody] YuklemePlaniElleDenetleQuery query, CancellationToken ct)
        {
            query.PlanId = id;
            return (await mediator.Send(query, ct)).ToActionResult();
        }

        /// <summary>"Kalanı otomatik diz": araçlardaki yükler yerinde kalır, kalanlar yerleştirilir; kaydetmez.</summary>
        [HttpPost("{id:int}/yerlesim/tamamla")]
        public async Task<ActionResult> ElleTamamla(int id, [FromBody] YuklemePlaniElleTamamlaQuery query, CancellationToken ct)
        {
            query.PlanId = id;
            return (await mediator.Send(query, ct)).ToActionResult();
        }

        /// <summary>Elle yerleşimde eklenebilecek ekipmanlar (araç ekleme seçicisi).</summary>
        [HttpGet("{id:int}/yerlesim/ekipmanlar")]
        public async Task<ActionResult> ElleEkipmanlari(int id, CancellationToken ct) =>
            (await mediator.Send(new YuklemePlaniElleEkipmanlariQuery { PlanId = id }, ct)).ToActionResult();

        /// <summary>Elle düzenlenen yerleşimi yeni revizyon olarak kaydeder; arada başka biri kaydettiyse 409.</summary>
        [HttpPut("{id:int}/yerlesim")]
        public async Task<ActionResult> ElleKaydet(int id, [FromBody] YuklemePlaniElleKaydetCommand command, CancellationToken ct)
        {
            command.PlanId = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>Araç talep ve planlama raporu (PDF); son revizyonun yerleşimiyle.</summary>
        [HttpGet("{id:int}/rapor/arac-talebi")]
        public async Task<ActionResult> AracTalepRaporu(int id, CancellationToken ct) =>
            (await mediator.Send(new YuklemePlaniAracTalepRaporuQuery { PlanId = id }, ct)).ToFileResult();

        /// <summary>Araç bazlı yükleme planı raporu (PDF); son revizyonun yerleşimiyle.</summary>
        [HttpGet("{id:int}/rapor/yukleme-plani")]
        public async Task<ActionResult> YuklemePlaniRaporu(int id, CancellationToken ct) =>
            (await mediator.Send(new YuklemePlaniYuklemeRaporuQuery { PlanId = id }, ct)).ToFileResult();

        /// <summary>
        /// Hesaptan önce yük önizlemesi: seçilen projelerin plana gelecek sandıkları varsayılan izinlerle; kaydetmez
        /// (proje listesi uzun olabildiği için gövdede gönderilir).
        /// </summary>
        [HttpPost("yuk-onizleme")]
        public async Task<ActionResult> YukOnizleme([FromBody] PlanYukOnizlemeQuery query, CancellationToken ct) =>
            (await mediator.Send(query, ct)).ToActionResult();

        /// <summary>Excel ile toplu yük girişinin boş şablonu.</summary>
        [HttpGet("yuk-sablonu")]
        public async Task<IActionResult> YukSablonu(CancellationToken ct) =>
            (await mediator.Send(new PlanYukSablonuQuery(), ct)).ToFileResult();

        /// <summary>
        /// Excel yük dosyasının önizlemesi: satırları elle yük kurallarıyla denetler, yazmaz. Sorun varsa yük dönmez,
        /// sorunlar satır numarasıyla listelenir.
        /// </summary>
        [HttpPost("yuk-excel/onizle")]
        [RequestSizeLimit(DosyaGovdeSiniri)]
        [EnableRateLimiting(ApiServiceCollectionExtensions.DosyaYuklemeRateLimitPolicy)]
        public async Task<ActionResult> YukExcelOnizle(IFormFile dosya, CancellationToken ct)
        {
            if (dosya == null || dosya.Length == 0)
                return BadRequest(new { message = "Dosya seçilmedi." });

            await using var akis = dosya.OpenReadStream();
            return (await mediator.Send(new PlanYukExcelOnizleQuery
            {
                Dosya = akis,
                DosyaAdi = dosya.FileName,
                DosyaBoyutu = dosya.Length
            }, ct)).ToActionResult();
        }

        /// <summary>
        /// Tek adımlı plan hesabı: proje, sandık seçimleri, aile/tip, yükleme yeri tercihi ve yükler arası boşlukla planı kurar ve
        /// yerleşimi hesaplar; sonuç tek revizyondur. planId yoksa aynı projelerin en son planına (o da yoksa yeni plana)
        /// yazılır; proje seçilmeyen (yalnız elle/Excel yüklü) hesap her seferinde yeni plan açar. planId verildiyse arada
        /// başka biri hesapladıysa 409.
        /// </summary>
        [HttpPost("yerlesim-hesapla")]
        public async Task<ActionResult> PlanHesapla([FromBody] YuklemePlaniPlanHesaplaCommand command, CancellationToken ct) =>
            (await mediator.Send(command, ct)).ToActionResult();

        /// <summary>Otomatik yerleşim: sonuç yeni revizyon olarak yazılır; arada başka biri kaydettiyse 409.</summary>
        [HttpPost("{id:int}/hesapla")]
        public async Task<ActionResult> Hesapla(int id, [FromBody] YuklemePlaniHesaplaCommand command, CancellationToken ct)
        {
            command.PlanId = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }

        /// <summary>Kaynak farklarını uygulayan yeni revizyon.</summary>
        [HttpPost("{id:int}/kaynaktan-guncelle")]
        public async Task<ActionResult> KaynaktanGuncelle(int id, [FromBody] YuklemePlaniKaynaktanGuncelleCommand command, CancellationToken ct)
        {
            command.PlanId = id;
            return (await mediator.Send(command, ct)).ToActionResult();
        }
    }
}
