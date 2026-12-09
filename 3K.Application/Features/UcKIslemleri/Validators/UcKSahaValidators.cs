using FluentValidation;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Models;

namespace _3K.Application.Features.UcKIslemleri.Validators
{
    /// <summary>3K Sahası ürünleri: sayfa, arama, kapsam, proje tipi, 3K durumu (Core kuralı), sıralama ve tarih sınırları.</summary>
    public sealed class GetUcKSahaUrunleriQueryValidator : AbstractValidator<GetUcKSahaUrunleriQuery>
    {
        public GetUcKSahaUrunleriQueryValidator()
        {
            RuleFor(x => x.PageNumber).GreaterThan(0).WithMessage("Sayfa numarası 1'den küçük olamaz.");
            RuleFor(x => x.PageSize).InclusiveBetween(1, 100).WithMessage("Sayfa boyutu 1 ile 100 arasında olmalıdır.");
            RuleFor(x => x.Arama).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
            RuleFor(x => x.Kapsam).Must(UcKSahaKapsami.Gecerli).WithMessage("Geçersiz liste kapsamı.");
            RuleFor(x => x.ProjeTipiId)
                .Must(tip => !tip.HasValue || Enum.IsDefined(typeof(ProjeTipi), tip.Value))
                .WithMessage("Geçersiz proje tipi.");
            RuleFor(x => x.UcKDurumuId)
                .Must(durum => !durum.HasValue || UcKSahaKurali.ListeDurumu(durum.Value))
                .WithMessage("3K Sahası yalnız karşılama ve geri gönderilme durumlarını listeler.");
            RuleFor(x => x.Siralama)
                .Must(siralama => string.IsNullOrWhiteSpace(siralama) || UcKSahaSiralama.Gecerli(siralama))
                .WithMessage("Geçersiz sıralama alanı.");
            RuleFor(x => x)
                .Must(x => MakulTarih(x.KarsilamaBaslangic) && MakulTarih(x.KarsilamaBitis))
                .WithMessage("Tarih 2000–2100 aralığında olmalıdır.");
            RuleFor(x => x)
                .Must(x => !x.KarsilamaBaslangic.HasValue || !x.KarsilamaBitis.HasValue || x.KarsilamaBaslangic.Value.Date <= x.KarsilamaBitis.Value.Date)
                .WithMessage("Tarih aralığı geçersiz: başlangıç bitişten sonra olamaz.");
        }

        private static bool MakulTarih(DateTime? tarih) =>
            !tarih.HasValue ||
            (tarih.Value >= GetUcKSahaUrunleriQuery.EnErkenTarih && tarih.Value <= GetUcKSahaUrunleriQuery.EnGecTarih);
    }

    /// <summary>3K Sahası karşılama kayıtları: sayfa, arama, tür ve uygulanan tarih aralığı (en fazla bir yıl).</summary>
    public sealed class GetUcKKarsilamaGecmisiQueryValidator : AbstractValidator<GetUcKKarsilamaGecmisiQuery>
    {
        public GetUcKKarsilamaGecmisiQueryValidator()
        {
            RuleFor(x => x.PageNumber).GreaterThan(0).WithMessage("Sayfa numarası 1'den küçük olamaz.");
            RuleFor(x => x.PageSize).InclusiveBetween(1, 100).WithMessage("Sayfa boyutu 1 ile 100 arasında olmalıdır.");
            RuleFor(x => x.Arama).MaximumLength(100).WithMessage("Arama metni en fazla 100 karakter olabilir.");
            RuleFor(x => x.Tur).Must(UcKKarsilamaTuru.Gecerli).WithMessage("Geçersiz kayıt türü.");
            RuleFor(x => x)
                .Must(x => MakulTarih(x.Baslangic) && MakulTarih(x.Bitis))
                .WithMessage("Tarih 2000–2100 aralığında olmalıdır.");
            // Aralık kuralları uygulanan aralıkla denetlenir: yalnız başlangıç verilse bitiş bugündür, sınır delinmez.
            When(x => MakulTarih(x.Baslangic) && MakulTarih(x.Bitis), () =>
            {
                RuleFor(x => x)
                    .Must(x => x.EtkinAralik(TurkeyTime.Now) is var (baslangic, bitis) && baslangic <= bitis)
                    .WithMessage("Tarih aralığı geçersiz: başlangıç bitişten sonra olamaz.");
                RuleFor(x => x)
                    .Must(x => x.EtkinAralik(TurkeyTime.Now) is var (baslangic, bitis) && (bitis - baslangic).TotalDays <= 366)
                    .WithMessage("Tarih aralığı en fazla bir yıl olabilir.");
            });
        }

        private static bool MakulTarih(DateTime? tarih) =>
            !tarih.HasValue ||
            (tarih.Value >= GetUcKKarsilamaGecmisiQuery.EnErkenTarih && tarih.Value <= GetUcKKarsilamaGecmisiQuery.EnGecTarih);
    }
}
