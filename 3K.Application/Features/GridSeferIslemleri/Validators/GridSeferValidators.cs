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

/// <summary>Yeni sefer: araç, şoför ve açıklama sınırı.</summary>
public sealed class GridSeferOlusturCommandValidator : AbstractValidator<GridSeferOlusturCommand>
{
    public GridSeferOlusturCommandValidator()
    {
        RuleFor(x => x.AracId).GreaterThan(0).WithMessage(GridSeferKurali.AracZorunluMesaji);
        RuleFor(x => x.SoforId).GreaterThan(0).WithMessage(GridSeferKurali.SoforZorunluMesaji);
        RuleFor(x => x.Aciklama).Must(GridSeferKurali.AciklamaGecerli).WithMessage(NakliyeTanimKurali.AciklamaMesaji);
    }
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

/// <summary>Yola çıktı: kayıt kimliği, sürüm ve ekranda görülen yük (kalem sayısı, toplam miktar).</summary>
public sealed class GridSeferYolaCiktiCommandValidator : AbstractValidator<GridSeferYolaCiktiCommand>
{
    public GridSeferYolaCiktiCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
        RuleFor(x => x.KalemSayisi).NotNull().GreaterThanOrEqualTo(0).WithMessage(GridSeferKurali.YolaCikisOzetMesaji);
        RuleFor(x => x.ToplamMiktar).NotNull().GreaterThanOrEqualTo(0).WithMessage(GridSeferKurali.YolaCikisOzetMesaji);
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

/// <summary>Bağlanabilir kayıtlar: sefer kimliği ve arama sınırı.</summary>
public sealed class GridSeferBaglanabilirKayitlarQueryValidator : AbstractValidator<GridSeferBaglanabilirKayitlarQuery>
{
    public GridSeferBaglanabilirKayitlarQueryValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
        RuleFor(x => x.Arama).Must(v => (NakliyeTanimKurali.MetinNormalize(v)?.Length ?? 0) <= NakliyeTanimKurali.AramaEnFazla)
            .WithMessage(NakliyeTanimKurali.AramaMesaji);
    }
}

/// <summary>Kayıt bağlama: sefer kimliği, sürüm ve 1–200 farklı pozitif kayıt kimliği (Core kuralı).</summary>
public sealed class GridSeferKayitBaglaCommandValidator : AbstractValidator<GridSeferKayitBaglaCommand>
{
    public GridSeferKayitBaglaCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
        RuleFor(x => x.Version).GreaterThan(0u).WithMessage(NakliyeTanimKurali.SurumEksikMesaji);
        RuleFor(x => x.KayitIdler).Must(GridIrsaliyeKurali.BaglamaSecimiGecerli).WithMessage(GridIrsaliyeKurali.BaglamaSayisiMesaji);
    }
}

/// <summary>İrsaliye PDF'i: sefer kimliği.</summary>
public sealed class GridSeferIrsaliyeQueryValidator : AbstractValidator<GridSeferIrsaliyeQuery>
{
    public GridSeferIrsaliyeQueryValidator() => RuleFor(x => x.Id).GreaterThan(0).WithMessage("Sefer seçilmelidir.");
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
