using FluentValidation;
using _3K.Application.Features.ProjeMuduruIslemleri.Commands;
using _3K.Application.Features.ProjeMuduruIslemleri.Queries;
using _3K.Core.Models;

namespace _3K.Application.Features.ProjeMuduruIslemleri.Validators;

/// <summary>Atama adayları: arama metni sınırı.</summary>
public sealed class ProjeMuduruAdaylariQueryValidator : AbstractValidator<ProjeMuduruAdaylariQuery>
{
    public ProjeMuduruAdaylariQueryValidator() =>
        RuleFor(x => x.Arama).MaximumLength(ProjeMuduruKurali.AramaEnFazla).WithMessage(ProjeMuduruKurali.AramaMesaji);
}

/// <summary>Elle atama: kullanıcı verildiyse geçerli bir kimlik olmalı (boş = kaldır, geçerli istek).</summary>
public sealed class ProjeMuduruAtaCommandValidator : AbstractValidator<ProjeMuduruAtaCommand>
{
    public ProjeMuduruAtaCommandValidator() =>
        RuleFor(x => x.KullaniciId).GreaterThan(0).When(x => x.KullaniciId.HasValue)
            .WithMessage(ProjeMuduruKurali.KullaniciBulunamadiMesaji);
}

/// <summary>Geçmiş doldurma önizlemesi: durum süzgeci tanımlı bir değer olmalı (sayfa ve boyut sayfa kuralıyla sınırlanır).</summary>
public sealed class ProjeMuduruGecmisDoldurmaOnizleQueryValidator : AbstractValidator<ProjeMuduruGecmisDoldurmaOnizleQuery>
{
    public ProjeMuduruGecmisDoldurmaOnizleQueryValidator() =>
        RuleFor(x => x.Durum).IsInEnum().When(x => x.Durum.HasValue).WithMessage(ProjeMuduruGecmisDoldurmaKurali.DurumMesaji);
}

/// <summary>Geçmiş doldurma uygulaması: önizlemenin plan özeti ve çağrı başına proje sınırı (Core kuralı).</summary>
public sealed class ProjeMuduruGecmisDoldurCommandValidator : AbstractValidator<ProjeMuduruGecmisDoldurCommand>
{
    public ProjeMuduruGecmisDoldurCommandValidator()
    {
        RuleFor(x => x.PlanOzeti)
            .Must(ozet => ozet?.Trim().Length == ProjeMuduruGecmisDoldurmaKurali.PlanOzetiUzunlugu)
            .WithMessage(ProjeMuduruGecmisDoldurmaKurali.PlanOzetiEksikMesaji);
        RuleFor(x => x.EnFazlaProje)
            .InclusiveBetween(1, ProjeMuduruGecmisDoldurmaKurali.EnFazlaProje).When(x => x.EnFazlaProje.HasValue)
            .WithMessage(ProjeMuduruGecmisDoldurmaKurali.EnFazlaProjeMesaji);
    }
}
