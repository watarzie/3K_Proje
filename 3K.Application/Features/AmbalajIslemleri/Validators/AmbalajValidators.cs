using FluentValidation;
using _3K.Application.Features.AmbalajIslemleri.Commands;

namespace _3K.Application.Features.AmbalajIslemleri.Validators
{
    public sealed class AmbalajUretimDurumuGuncelleCommandValidator : AbstractValidator<AmbalajUretimDurumuGuncelleCommand>
    {
        public AmbalajUretimDurumuGuncelleCommandValidator()
        {
            RuleFor(x => x.Id).GreaterThan(0);
            RuleFor(x => x.Durum).IsInEnum();
            RuleFor(x => x.Aciklama).MaximumLength(1000);
        }
    }

    public sealed class AmbalajProjeUretimiGeriAlCommandValidator : AbstractValidator<AmbalajProjeUretimiGeriAlCommand>
    {
        public AmbalajProjeUretimiGeriAlCommandValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0);
            RuleFor(x => x.Aciklama).MaximumLength(1000);
        }
    }

    public sealed class AmbalajTamamlananOlculeriGuncelleCommandValidator : AbstractValidator<AmbalajTamamlananOlculeriGuncelleCommand>
    {
        public AmbalajTamamlananOlculeriGuncelleCommandValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0);
            // Seçim isteğe bağlıdır ama alan gönderilirse liste olmalıdır: açık null 500 yerine 400 alır (boş seçim = bütün
            // tamamlanmış kaynaklı kayıtlar; ön yüz boş seçimde alanı hiç göndermez).
            RuleFor(x => x.KayitIdleri).NotNull().WithMessage("Kayıt seçimi geçersiz; seçim yoksa boş liste gönderin.");
            RuleFor(x => x.KayitIdleri).Must(ids => ids.Count <= AmbalajUretimFormuOlusturucu.EnFazlaKayit)
                .WithMessage($"Tek seferde en fazla {AmbalajUretimFormuOlusturucu.EnFazlaKayit} kayıt seçilebilir.")
                .When(x => x.KayitIdleri != null);
            RuleForEach(x => x.KayitIdleri).GreaterThan(0);
            RuleFor(x => x.Gerekce).MaximumLength(1000);
        }
    }

    public sealed class AmbalajOzelSandikFinansCommandValidator : AbstractValidator<AmbalajOzelSandikFinansCommand>
    {
        public AmbalajOzelSandikFinansCommandValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0);
            RuleFor(x => x.FinansTarihi!.Value).Must(Core.Models.FinansTarihKurallari.GecerliTarih)
                .WithMessage("Geçerli bir finans tarihi girin.")
                .When(x => x.FinansTarihi.HasValue);
            RuleFor(x => x.FinansTarihi).Null().When(x => !x.Aktar)
                .WithMessage("Finans tarihi yalnız finansa aktarırken girilir.");
            RuleFor(x => x.Gerekce).MaximumLength(1000);
        }
    }
}
