using FluentValidation;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri.Validators;

/// <summary>Sefer listesi: durum değeri, tarih aralığı ve arama sınırı (Core kuralları).</summary>
public sealed class GridSeferleriQueryValidator : AbstractValidator<GridSeferleriQuery>
{
    public GridSeferleriQueryValidator()
    {
        RuleFor(x => x.Durum).Must(d => GridSeferKurali.DurumGecerli(d!.Value)).When(x => x.Durum.HasValue)
            .WithMessage("Sefer durumu geçersiz.");
        RuleFor(x => x).Must(x => GridSeferKurali.TarihAraligiGecerli(x.Baslangic, x.Bitis))
            .WithMessage(GridSeferKurali.TarihAraligiMesaji);
        RuleFor(x => x.Arama).Must(v => (NakliyeTanimKurali.MetinNormalize(v)?.Length ?? 0) <= NakliyeTanimKurali.AramaEnFazla)
            .WithMessage(NakliyeTanimKurali.AramaMesaji);
    }
}

/// <summary>Sefer detayı: kayıt kimliği.</summary>
public sealed class GridSeferDetayQueryValidator : AbstractValidator<GridSeferDetayQuery>
{
    public GridSeferDetayQueryValidator() => RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
}

/// <summary>Sefer düzenleme: kayıt kimliği, sürüm, araç, şoför ve açıklama sınırı.</summary>
public sealed class GridSeferGuncelleCommandValidator : AbstractValidator<GridSeferGuncelleCommand>
{
    public GridSeferGuncelleCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
        RuleFor(x => x.AracId).GreaterThan(0).WithMessage(GridSeferKurali.AracZorunluMesaji);
        RuleFor(x => x.SoforId).GreaterThan(0).WithMessage(GridSeferKurali.SoforZorunluMesaji);
        RuleFor(x => x.Aciklama).Must(GridSeferKurali.AciklamaGecerli).WithMessage(NakliyeTanimKurali.AciklamaMesaji);
    }
}

/// <summary>İptal: kayıt kimliği, sürüm ve 5–500 karakter gerekçe.</summary>
public sealed class GridSeferIptalCommandValidator : AbstractValidator<GridSeferIptalCommand>
{
    public GridSeferIptalCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
        RuleFor(x => x.Gerekce).Must(GridSeferKurali.GerekceGecerli).WithMessage(GridSeferKurali.GerekceMesaji);
    }
}

/// <summary>İrsaliye PDF'i: sefer kimliği.</summary>
public sealed class GridSeferIrsaliyeQueryValidator : AbstractValidator<GridSeferIrsaliyeQuery>
{
    public GridSeferIrsaliyeQueryValidator() => RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
}

/// <summary>
/// İrsaliye oluşturma: işlem anahtarı, araç, şoför, açıklama sınırı ve seçim (en az bir kalem ya da kayıt; en çok 200 + 200;
/// tekrarsız; kalem ve kayıt miktarı &gt; 0 ve en çok 4 ondalık). Kayıt sınırı ve tekrarsızlık miktarsız ve miktarlı kayıt
/// seçiminin birleşimine uygulanır; seçilen miktarın kaydı aşmaması kayda bağlıdır ve komutta denetlenir (409). Kurallar
/// Core'dadır; handler aynı denetimi doğrulayıcı atlansa da yapar.
/// </summary>
public sealed class GridIrsaliyeOlusturCommandValidator : AbstractValidator<GridIrsaliyeOlusturCommand>
{
    public GridIrsaliyeOlusturCommandValidator()
    {
        RuleFor(x => x.AracId).GreaterThan(0).WithMessage(GridSeferKurali.AracZorunluMesaji);
        RuleFor(x => x.SoforId).GreaterThan(0).WithMessage(GridSeferKurali.SoforZorunluMesaji);
        RuleFor(x => x.Aciklama).Must(GridSeferKurali.AciklamaGecerli).WithMessage(NakliyeTanimKurali.AciklamaMesaji);
        RuleFor(x => x).Custom((x, ctx) =>
        {
            if (GridIrsaliyeCommandHandlers.SecimHatasi(x.IslemAnahtari, x.Kalemler, x.KayitIdler, x.Kayitlar) is { } hata)
                ctx.AddFailure(hata);
        });
    }
}

/// <summary>Mevcut irsaliyeye ek: sefer kimliği, sürüm ve oluşturmayla aynı seçim kuralları.</summary>
public sealed class GridIrsaliyeyeEkleCommandValidator : AbstractValidator<GridIrsaliyeyeEkleCommand>
{
    public GridIrsaliyeyeEkleCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
        RuleFor(x => x).Custom((x, ctx) =>
        {
            if (GridIrsaliyeCommandHandlers.SecimHatasi(x.IslemAnahtari, x.Kalemler, x.KayitIdler, x.Kayitlar) is { } hata)
                ctx.AddFailure(hata);
        });
    }
}

/// <summary>İrsaliye kalemleri Excel'i: sefer kimliği ve (verildiyse) 1 ya da daha büyük revizyon.</summary>
public sealed class GridIrsaliyeExcelQueryValidator : AbstractValidator<GridIrsaliyeExcelQuery>
{
    public GridIrsaliyeExcelQueryValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
        RuleFor(x => x.Revizyon).GreaterThanOrEqualTo(1).When(x => x.Revizyon.HasValue).WithMessage(GridIrsaliyeKurali.RevizyonMesaji);
    }
}

/// <summary>Sefer raporu PDF'i: sefer kimliği.</summary>
public sealed class GridSeferRaporuQueryValidator : AbstractValidator<GridSeferRaporuQuery>
{
    public GridSeferRaporuQueryValidator() => RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
}

/// <summary>Dönem raporu: biçim, durum değeri, tarih aralığı ve arama sınırı (liste süzgeciyle aynı Core kuralları).</summary>
public sealed class GridSeferDonemRaporuQueryValidator : AbstractValidator<GridSeferDonemRaporuQuery>
{
    public GridSeferDonemRaporuQueryValidator()
    {
        RuleFor(x => x.Format).Must(f => SevkiyatRaporBicimleri.Coz(f) is not null).WithMessage(GridIrsaliyeKurali.RaporBicimiMesaji);
        RuleFor(x => x.Durum).Must(d => GridSeferKurali.DurumGecerli(d!.Value)).When(x => x.Durum.HasValue)
            .WithMessage("Sefer durumu geçersiz.");
        RuleFor(x => x).Must(x => GridSeferKurali.TarihAraligiGecerli(x.Baslangic, x.Bitis))
            .WithMessage(GridSeferKurali.TarihAraligiMesaji);
        RuleFor(x => x.Arama).Must(v => (NakliyeTanimKurali.MetinNormalize(v)?.Length ?? 0) <= NakliyeTanimKurali.AramaEnFazla)
            .WithMessage(NakliyeTanimKurali.AramaMesaji);
    }
}
