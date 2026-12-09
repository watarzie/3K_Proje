using FluentValidation;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.Validators
{
    /// <summary>
    /// Grid'den madde sonucu (C-23): proje ve sandık seçilmiş olmalı; madde, sonuç, uygunsuzluk açıklaması ve gerekçe 3K
    /// işaretleme doğrulayıcısıyla aynı Core kurallarıyla denetlenir (<see cref="SandikKaliteMaddeKurali"/>).
    /// </summary>
    public class GridSandikKaliteMaddesiIsaretleCommandValidator : AbstractValidator<GridSandikKaliteMaddesiIsaretleCommand>
    {
        public GridSandikKaliteMaddesiIsaretleCommandValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
            RuleFor(x => x.MaddeTanimId).GreaterThan(0).WithMessage(SandikKaliteMaddeKurali.GecersizMaddeMesaji);
            RuleFor(x => x.Sonuc)
                .Must(SandikKaliteMaddeKurali.SonucGecerliMi)
                .WithMessage(SandikKaliteMaddeKurali.GecersizSonucMesaji);
            RuleFor(x => x.UygunsuzlukAciklamasi)
                .Must((x, a) => !SandikKaliteMaddeKurali.SonucGecerliMi(x.Sonuc)
                                || SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(x.Sonuc, a) == null)
                .WithMessage(x => SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(x.Sonuc, x.UygunsuzlukAciklamasi)!);
            RuleFor(x => x.Gerekce)
                .Must(g => SandikKaliteMaddeKurali.GerekceUzunlukHatasi(g) == null)
                .WithMessage(SandikKaliteOnayKurali.GerekceUzunMesaji);
        }
    }

    /// <summary>Grid'den kalite onayı: proje ve sandık seçilmiş olmalı; uygunluk handler'da denetlenir.</summary>
    public class GridSandikKaliteOnaylaCommandValidator : AbstractValidator<GridSandikKaliteOnaylaCommand>
    {
        public GridSandikKaliteOnaylaCommandValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }

    /// <summary>Grid'den onay kaldırma: gerekçe 3K'daki Core kuralıyla doğrulanır (kırpılmış, boş olamaz, en fazla 500).</summary>
    public class GridSandikKaliteOnayiKaldirCommandValidator : AbstractValidator<GridSandikKaliteOnayiKaldirCommand>
    {
        public GridSandikKaliteOnayiKaldirCommandValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
            RuleFor(x => x.Gerekce)
                .Must(g => SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(g) == null)
                .WithMessage(x => SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(x.Gerekce)!);
        }
    }

    public class GetGridSandikKaliteKontrolQueryValidator : AbstractValidator<GetGridSandikKaliteKontrolQuery>
    {
        public GetGridSandikKaliteKontrolQueryValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }

    public class GetGridSandikKaliteOnayGecmisiQueryValidator : AbstractValidator<GetGridSandikKaliteOnayGecmisiQuery>
    {
        public GetGridSandikKaliteOnayGecmisiQueryValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }
}
