using FluentValidation;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Validators
{
    public class SandikKaliteOnaylaCommandValidator : AbstractValidator<SandikKaliteOnaylaCommand>
    {
        public SandikKaliteOnaylaCommandValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }

    /// <summary>Toplu onay: 1–250 sandık, her kimlik pozitif ve bir kez.</summary>
    public class TopluSandikKaliteOnaylaCommandValidator : AbstractValidator<TopluSandikKaliteOnaylaCommand>
    {
        public TopluSandikKaliteOnaylaCommandValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje seçin.");
            RuleFor(x => x.SandikIds)
                .Cascade(CascadeMode.Stop)
                .Must(ids => ids is { Count: > 0 }).WithMessage("Onaylanacak sandıkları seçin.")
                .Must(ids => ids.Count <= SandikKaliteOnayKurali.TopluEnFazlaSandik)
                .WithMessage($"Tek işlemde en fazla {SandikKaliteOnayKurali.TopluEnFazlaSandik} sandık onaylanabilir.")
                .Must(ids => ids.All(id => id > 0)).WithMessage("Geçersiz sandık seçimi.")
                .Must(ids => ids.Distinct().Count() == ids.Count).WithMessage("Aynı sandık birden fazla seçilmiş.");
        }
    }

    /// <summary>Elle kaldırma gerekçesi Core kuralıyla doğrulanır (kırpılmış, boş olamaz, en fazla 500 karakter).</summary>
    public class SandikKaliteOnayiKaldirCommandValidator : AbstractValidator<SandikKaliteOnayiKaldirCommand>
    {
        public SandikKaliteOnayiKaldirCommandValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
            RuleFor(x => x.Gerekce)
                .Must(g => SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(g) == null)
                .WithMessage(x => SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(x.Gerekce)!);
        }
    }

    public class GetSandikKaliteOnayGecmisiQueryValidator : AbstractValidator<GetSandikKaliteOnayGecmisiQuery>
    {
        public GetSandikKaliteOnayGecmisiQueryValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }
}
