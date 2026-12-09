---
paths:
  - "3K.Application/**"
  - "3K_API/**"
  - "3K.Core/Models/**"
  - "3K.Core/Interfaces/**"
---

# Bir özellik nasıl yazılır

Akış: **Controller → Command/Query → (Authorization → Proje görünürlüğü → Validation → Approval) → Handler → Servis/Repository → Core modeli/kuralı**.
Finans'a özgü tabanlar ve yardımcılar `.claude/rules/finans.md`'dedir.

## Command / Query

- Her use case bir request sınıfıdır; yetki isteğin kendisinde bildirilir:
  - `ISecuredRequest` + `IRequiresMenuPermission` (`RequiredMenuKod`, `RequiredYetkiTipi` = `YetkiTipi.R` görüntüleme / `YetkiTipi.W` işlem).
  - Birden çok izin gerekiyorsa `IRequiresMenuPermissions.RequiredMenuPermissions` (`MenuPermissionRequirement.Read(kod)` / `.Write(kod)`; varsayılan AND, `PermissionMatch => MenuPermissionMatch.Any` açıkça belirtilir).
  - Proje/sandık bağlamlı izinler `IRequiresProjectMenuPermission` / `IRequiresSandikMenuPermission` ile ya da `RequestMenuPermissionResolver` içinde tanımlanır (proje tipi DB'den okunur, istemciden değil).
    Birden çok projeden satır/kayıt taşıyan istekte (ör. `GridIrsaliyeOlusturCommand`) izin kimliklerden tipe çözülür (AND); olmayan ya da silinmiş kimlik 403'tür (kapalı başarısız), geçersiz seçimde yalnız sabit ekran izni istenir ki doğrulayıcının 400'ü korunsun.
  - `ISecuredRequest` olmayan istek, açık istisna listesinde (`MenuAuthorizationExceptions`) değilse 403 alır.

## Handler

- Handler orkestre eder (yükle → kuralı kontrol et → değiştir → kaydet → döndür) ve yalnız Core soyutlamalarına bağlıdır. Constructor injection; `IServiceProvider`'dan servis çözme yok.
- Beklenen retler `Result.Failure(mesaj, kod)` ile döner. `Result` yapamayan derin servisler kullanıcıya gösterilecek reddi `IsKuraliException` (varsayılan 400, `IsKuraliException.Cakisma(...)` = 409) veya `KayitBulunamadiException` (404) ile bildirir; pipeline durum koduna çevirir. `InvalidOperationException` mesajı kullanıcıya ulaşmaz.
- Hepsi-ya-hiçbiri akışlar: `unitOfWork.ExecuteAtomicAsync(...)` (başarısız `Result` dönünce de geri alır). `IUnitOfWork.ExecuteInTransactionAsync` delegate normal dönerse commit eder; yalnız bilinçli kısmi başarı akışlarında kullan.
- Her `CancellationToken` aktarılır; `.Result`/`.Wait()` yok; aynı `DbContext` üzerinde `Task.WhenAll` yok.

## Validator

- FluentValidation, `AddValidatorsFromAssembly` ile otomatik kaydolur; dosya `Validators/` altında, sınıf adı `<Request>Validator`.
- Kurallar Core'daki aynı kural fonksiyonunu çağırır (ör. `FinansTarihKurallari.GecerliTarih`, `FinansGerekceKurali.Gecerli`); kuralı validator'da yeniden yazma.

## Controller

- Controller yalnız bind eder, MediatR'a gönderir ve `ToActionResult()` ile eşler; iş kuralı ve veri erişimi yoktur.
- `ResultExtensions.ToActionResult()` (`3K_API/Extensions`): başarıda ham DTO (200), `StatusCode == 202` ise "onaya sunuldu" gövdesi; hata gövdesi her yerde `{ message, issues? }` ve 401/403/404/409/429/500/400 eşlemesi. Dosya için `Result<DosyaIcerigi>` + `ToFileResult()`.
- **202 = onay kuyruğuna alındı, uygulanmadı.**
- Ekran istekleri Application `DTOs` altındaki record'lardır ve kendilerini servis modeline çevirir (ör. `FinansGiderKaydetDto.GiderModeli()`).

## Modeller ve DTO'lar

- Servis giriş modelleri `3K.Core/Models` altında genelde `sealed record` (ör. `FinansGiderKaydetModel`); yanıt modelleri çoğunlukla `init` özellikli `sealed class` (ör. `FinansGiderModel`).

## Pipeline davranışları: proje görünürlüğü, dışa aktarım sınırı ve hata loglama

- Proje görünürlüğü (Y-21): `ProjeGorunurlukBehavior` yetkiden sonra, doğrulamadan önce çalışır; istekteki proje/sandık/çeki satırı/içerik/sevk/saha aktarımı/onay kimliklerini `ProjeBaglamCozucu` ile projelere çözer ve hepsi kullanıcının kapsamında olmalıdır. Görünmeyen, olmayan ve çözülemeyen kayıt aynı 403'ü alır. `proje-tum-projeler` R olan kullanıcıda sorgu atılmaz. Her korumalı istek `ProjeGorunurlukSiniflandirmaTests` içinde üç sınıftan birindedir: **kapı** (kimlik taşır), **liste** (projeler arası; sorgusunda `ProjeGorunurlukKurali` süzgeciyle, sayfalama ve toplamdan önce süzülür) ya da **bağımsız** (Ambalaj, Finans, Yükleme, Stok, kullanıcı/rol/bildirim gibi kapsam dışı modüller). Yeni istek ekleyince sınıfını o teste yaz; sınıfsız istek testi kırar. Ayrıntı `docs/guvenlik/SUNUCU_YETKI_ESLEMESI.md`.
- Yanıtı `Result<DosyaIcerigi>` olan her istek (PDF/Excel/etiket, dosya indirme) `DisaAktarimHizSiniriBehavior` ile kullanıcı başına 20/dk sınırlanır (429); yeni dosya ucu için attribute gerekmez. Dosya döndürmeyen ama çok sayıda kayıtlı dosya açan ağır istek `IDosyaOkuyanAgirIstek` ile işaretlenir ve aynı kotadan düşer (ör. proje müdürü geçmiş doldurma uygulaması). Yalnız bazı çağrıları ağır olan istek işaretlenmez; kotayı handler içinde, ağır işten önce düşer (ör. önbellekten sayfalanan geçmiş doldurma önizlemesi). Kişisel veri (ör. tam TC) içeren dosya ucu ayrı izin ister (`RequiredMenuPermissions`, AND), controller'da `Cache-Control: no-store` gönderir, veriyi tek salt-okunur REPEATABLE READ okumayla kurar ve numarasız Warning izi yazar (örnek `GridSeferIrsaliyeQuery` / `GridSeferleriController.Irsaliye`). Genel API sınırı ve giriş/2FA sınırları API katmanındadır (`HizSiniriBolumleri`, `docs/guvenlik/GIRIS_VE_HIZ_SINIRI.md`).
- Başarısız her istek (400/401/403/404/409/429; 500 hariç, o zaten Error) `IsHatasiLoglamaBehavior` ile tek satır Warning loglanır: istek adı, kullanıcı, mesaj ve `IstekGirdisi` ile maskelenmiş girdi (500 için aynı girdi `UnhandledExceptionBehavior`'ın Error satırında).
  - Parola/token/anahtar/doğrulama kodu ve TC kimlik numarası (adında `kimlik`/`tckn` geçen) alanları `***`; e-posta alanı biçimliyse kısmen (`de***@gmail.com`), değilse tamamen gizlenir (kutuya yanlışlıkla yazılan şifre loga düşmez). Alan adından bağımsız olarak her metin değerindeki geçerli TC biçimli 11 haneli dizi de `***` olur; kişisel numaranın bir kısmının yazılabildiği serbest metin alanı (ör. şoför araması) `[LogdaRakamGizle]` ile işaretlenir ve rakamları `*` yazılır. Dosya akışı ve bayt dizisi yalnız boyutuyla yazılır. Yeni gizli alan adı ya da işaretli alan eklenirse `IstekGirdisi` ve `IsHatasiLoglamaBehaviorTests`'i güncelle. Kişisel veri taşıyan istek onaya bağlanmaz (onaylı komutun gövdesi onay kuyruğunda saklanır); ayrıntı `docs/guvenlik/KISISEL_VERI_VE_LOG_MASKESI.md`.
  - Satırdaki `CorrelationId`, yanıtın `X-Correlation-ID` başlığıdır; ön yüz hata bildiriminde (401 hariç) "Takip: …" olarak gösterir. Tek takip kodu budur: sunucu ayrı kod üretmez, yanıt mesajına kod yazmaz ve log şablonunda `CorrelationId`/`TakipKodu` adlı özellik kullanmaz (istek kodunu ezer). Kalıcı kayda kod gerekiyorsa `ITakipKoduSaglayici` (ör. onay yürütme hatası).
  - Service log 30 gün, trace log 7 gün saklanır.
