using FluentValidation;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Validators
{
    public class GetSandikMalzemeleriQueryValidator : AbstractValidator<GetSandikMalzemeleriQuery>
    {
        public GetSandikMalzemeleriQueryValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }

    /// <summary>
    /// Malzeme listesi Core kuralıyla doğrulanır (<see cref="SandikMalzemeKurali.ListeHatasi"/>): en fazla 100 satır, ad
    /// boş değil ve en fazla 200 karakter, geçerli birim, miktar sıfırdan büyük ve en fazla 4 ondalık, açıklama en fazla
    /// 500 karakter, aynı malzeme ve birim bir kez. Sürüm zorunludur.
    /// </summary>
    public class SandikMalzemeleriKaydetCommandValidator : AbstractValidator<SandikMalzemeleriKaydetCommand>
    {
        public SandikMalzemeleriKaydetCommandValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
            RuleFor(x => x.Surum)
                .Must(s => !string.IsNullOrWhiteSpace(s)).WithMessage(SandikMalzemeKurali.SurumBosMesaji)
                // Bozuk uzun değer yine 400; biçimi tutan ama eski sürüm handler'da 409'dur.
                .MaximumLength(64).WithMessage(SandikMalzemeKurali.SurumBosMesaji);
            RuleFor(x => x.Satirlar)
                .Cascade(CascadeMode.Stop)
                .Must(s => s is not null && s.All(x => x is not null)).WithMessage(SandikMalzemeKurali.SatirKimligiGecersizMesaji)
                .Must(s => SandikMalzemeKurali.ListeHatasi(s.Select(x => x.Satir()).ToList()) == null)
                .WithMessage(x => SandikMalzemeKurali.ListeHatasi(x.Satirlar.Select(s => s.Satir()).ToList())!);
        }
    }

    public class GetSandikMalzemeAdlariQueryValidator : AbstractValidator<GetSandikMalzemeAdlariQuery>
    {
        public GetSandikMalzemeAdlariQueryValidator()
        {
            RuleFor(x => x.Arama)
                .Must(a => a is null || a.Trim().Length <= SandikMalzemeKurali.AramaEnFazlaUzunluk)
                .WithMessage(SandikMalzemeKurali.AramaUzunMesaji)
                .Must(a => !SandikMalzemeKurali.KontrolKarakteriVar(a))
                .WithMessage(SandikMalzemeKurali.KontrolKarakteriMesaji);
        }
    }
}
