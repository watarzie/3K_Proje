using FluentValidation;
using _3K.Application.Features.GridNakliyeIslemleri.Commands;
using _3K.Application.Features.GridNakliyeIslemleri.Queries;
using _3K.Core.Models;

namespace _3K.Application.Features.GridNakliyeIslemleri.Validators;

/// <summary>Araç listesi: arama metni sınırı.</summary>
public sealed class AraclarQueryValidator : AbstractValidator<AraclarQuery>
{
    public AraclarQueryValidator() =>
        RuleFor(x => x.Arama).MaximumLength(NakliyeTanimKurali.AramaEnFazla).WithMessage(NakliyeTanimKurali.AramaMesaji);
}

/// <summary>Şoför listesi: arama metni sınırı. İçerik kısıtlanmaz; arama yalnız ad soyadda yapılır.</summary>
public sealed class SoforlerQueryValidator : AbstractValidator<SoforlerQuery>
{
    public SoforlerQueryValidator() =>
        RuleFor(x => x.Arama).MaximumLength(NakliyeTanimKurali.AramaEnFazla).WithMessage(NakliyeTanimKurali.AramaMesaji);
}

/// <summary>
/// Araç gövdesinin ortak kuralları (ekleme ve güncelleme komutlarına <c>Include</c> edilir); kurallar Core'daki
/// <see cref="AracKurali"/> fonksiyonlarıdır. İç sınıftır; tek başına kayda girmez.
/// </summary>
internal sealed class AracKaydiValidator : AbstractValidator<AracKaydiIstegi>
{
    public AracKaydiValidator()
    {
        RuleFor(x => x.Plaka).Must(AracKurali.PlakaGecerli).WithMessage(AracKurali.PlakaMesaji);
        RuleFor(x => x.AracTipi).Must(AracKurali.AracTipiGecerli).WithMessage(AracKurali.AracTipiMesaji);
        RuleFor(x => x.MarkaModel).Must(AracKurali.MarkaModelGecerli).WithMessage(AracKurali.MarkaModelMesaji);
        RuleFor(x => x.AzamiYukKg).Must(AracKurali.AzamiYukGecerli).WithMessage(AracKurali.AzamiYukMesaji);
        RuleFor(x => x.Aciklama).Must(v => NakliyeTanimKurali.IstegeBagliMetinGecerli(v, NakliyeTanimKurali.AciklamaEnFazla))
            .WithMessage(NakliyeTanimKurali.AciklamaMesaji);
    }
}

/// <summary>Yeni araç: ortak araç gövdesi kuralları.</summary>
public sealed class AracEkleCommandValidator : AbstractValidator<AracEkleCommand>
{
    public AracEkleCommandValidator() => Include(new AracKaydiValidator());
}

/// <summary>Araç güncelleme: kayıt kimliği, sürüm, zorunlu aktif/pasif bilgisi ve ortak araç gövdesi kuralları.</summary>
public sealed class AracGuncelleCommandValidator : AbstractValidator<AracGuncelleCommand>
{
    public AracGuncelleCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Araç seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
        // Gövdede olmayan alan "pasif" sayılmaz: eksik alan kaydı sessizce pasife almasın.
        RuleFor(x => x.Aktif).NotNull().WithMessage(NakliyeTanimKurali.AktifZorunluMesaji);
        Include(new AracKaydiValidator());
    }
}

/// <summary>
/// Yeni şoför: ad soyad ve zorunlu TC kimlik numarası. Mesajlar sabittir; girilen numara hiçbir mesaja yazılmaz.
/// </summary>
public sealed class SoforEkleCommandValidator : AbstractValidator<SoforEkleCommand>
{
    public SoforEkleCommandValidator()
    {
        RuleFor(x => x.AdSoyad).Must(SoforKurali.AdSoyadGecerli).WithMessage(SoforKurali.AdSoyadMesaji);
        RuleFor(x => x.TcKimlikNo).Cascade(CascadeMode.Stop)
            .Must(v => TcKimlikNoKurali.Normalize(v) != null).WithMessage(TcKimlikNoKurali.ZorunluMesaji)
            .Must(TcKimlikNoKurali.Gecerli).WithMessage(TcKimlikNoKurali.GecersizMesaji);
        RuleFor(x => x.Aciklama).Must(v => NakliyeTanimKurali.IstegeBagliMetinGecerli(v, NakliyeTanimKurali.AciklamaEnFazla))
            .WithMessage(NakliyeTanimKurali.AciklamaMesaji);
    }
}

/// <summary>
/// Şoför güncelleme: TC kimlik numarası boş bırakılabilir (kimlik değişmez); doluysa geçerli olmalıdır. Aktif/pasif
/// bilgisi zorunludur.
/// </summary>
public sealed class SoforGuncelleCommandValidator : AbstractValidator<SoforGuncelleCommand>
{
    public SoforGuncelleCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Şoför seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
        // Gövdede olmayan alan "pasif" sayılmaz: eksik alan kaydı sessizce pasife almasın.
        RuleFor(x => x.Aktif).NotNull().WithMessage(NakliyeTanimKurali.AktifZorunluMesaji);
        RuleFor(x => x.AdSoyad).Must(SoforKurali.AdSoyadGecerli).WithMessage(SoforKurali.AdSoyadMesaji);
        RuleFor(x => x.TcKimlikNo).Must(TcKimlikNoKurali.Gecerli).WithMessage(TcKimlikNoKurali.GecersizMesaji)
            .When(x => TcKimlikNoKurali.Normalize(x.TcKimlikNo) != null);
        RuleFor(x => x.Aciklama).Must(v => NakliyeTanimKurali.IstegeBagliMetinGecerli(v, NakliyeTanimKurali.AciklamaEnFazla))
            .WithMessage(NakliyeTanimKurali.AciklamaMesaji);
    }
}

/// <summary>Kimlik silme: kayıt kimliği ve sürüm.</summary>
public sealed class SoforKimlikSilCommandValidator : AbstractValidator<SoforKimlikSilCommand>
{
    public SoforKimlikSilCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Şoför seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
    }
}
