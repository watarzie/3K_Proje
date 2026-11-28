using FluentValidation;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Core.Enums;

namespace _3K.Application.Features.GridIslemleri.Validators
{
    public class GridDurumGuncelleCommandValidator : AbstractValidator<GridDurumGuncelleCommand>
    {
        public GridDurumGuncelleCommandValidator()
        {
            RuleFor(x => x.CekiSatiriId).GreaterThan(0).WithMessage("Geçerli bir ürün ID belirtilmeli.");
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.YeniDurumId).GreaterThan(0).WithMessage("Yeni durum belirtilmeli.");
            RuleFor(x => x.GridGelenAdet)
                .PrecisionScale(18, 4, false)
                .When(x => x.GridGelenAdet.HasValue)
                .WithMessage("Grid gelen miktarı en fazla 14 tam ve 4 ondalık basamak içerebilir.");
            RuleFor(x => x.TrafoSevkAdet)
                .PrecisionScale(18, 4, false)
                .When(x => x.TrafoSevkAdet.HasValue)
                .WithMessage("Trafo sevk miktarı en fazla 14 tam ve 4 ondalık basamak içerebilir.");
            RuleFor(x => x.SevkMiktari)
                .PrecisionScale(18, 4, false)
                .When(x => x.SevkMiktari.HasValue)
                .WithMessage("Sevk miktarı en fazla 14 tam ve 4 ondalık basamak içerebilir.");
            RuleFor(x => x)
                .Must(x => !x.SevkMiktari.HasValue ||
                           x.SevkMiktari.Value <= 0 ||
                           x.GridSevkDurumuId == (int)GridSevkDurum.SevkEdildi)
                .WithMessage("Sevk adeti girildiyse Grid sevk durumu 'Sevk Edildi' seçilmelidir.");
            RuleFor(x => x.GridSeferiId).GreaterThan(0).When(x => x.GridSeferiId.HasValue)
                .WithMessage("Geçerli bir Grid seferi seçilmelidir.");
        }
    }

    public class GridTopluSevkCommandValidator : AbstractValidator<GridTopluSevkCommand>
    {
        public GridTopluSevkCommandValidator()
        {
            RuleFor(x => x.ProjeId).GreaterThan(0).WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.CekiSatiriIdler).NotEmpty().WithMessage("En az bir ürün seçilmeli.");
            RuleFor(x => x.GridSeferiId).GreaterThan(0).When(x => x.GridSeferiId.HasValue)
                .WithMessage("Geçerli bir Grid seferi seçilmelidir.");
        }
    }

    public class SurecDurumGuncelleCommandValidator : AbstractValidator<SurecDurumGuncelleCommand>
    {
        public SurecDurumGuncelleCommandValidator()
        {
            RuleFor(x => x.ProjeId)
                .GreaterThan(0)
                .WithMessage("Geçerli bir proje ID belirtilmeli.");
            RuleFor(x => x.CekiSatiriIdler)
                .NotEmpty()
                .WithMessage("En az bir ürün seçilmeli.");
            RuleForEach(x => x.CekiSatiriIdler)
                .GreaterThan(0)
                .WithMessage("Geçersiz ürün ID değeri gönderildi.");
            RuleFor(x => x.SurecDurumId)
                .Must(id => Enum.IsDefined(typeof(SurecDurum), id))
                .WithMessage("Geçerli bir süreç durumu seçilmelidir.");
        }
    }
}
