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

    /// <summary>
    /// Kontrol maddesi sonucu (C-20, C-21): madde tanımı kimliği pozitif (varlığı ve aktifliği handler'da); sonuç boş (kaldır),
    /// Uygun ya da Uygun değil; Uygun değilde uygunsuzluk açıklaması zorunlu (kırpılmış, en fazla 500, kontrol karakteri yok).
    /// Gerekçe isteğe bağlı ama kırpıldıktan sonra en fazla 500 karakter; onaylı sandıkta zorunluluğu sandığın durumuna bağlı
    /// olduğu için handler'da denetlenir.
    /// </summary>
    public class SandikKaliteMaddesiIsaretleCommandValidator : AbstractValidator<SandikKaliteMaddesiIsaretleCommand>
    {
        public SandikKaliteMaddesiIsaretleCommandValidator()
        {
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

    public class GetSandikKaliteKontrolQueryValidator : AbstractValidator<GetSandikKaliteKontrolQuery>
    {
        public GetSandikKaliteKontrolQueryValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }

    /// <summary>Madde tanımı ekleme: başlık zorunlu (en fazla 200), açıklama isteğe bağlı (en fazla 1000); kırpılarak.</summary>
    public class KaliteMaddeTanimiEkleCommandValidator : AbstractValidator<KaliteMaddeTanimiEkleCommand>
    {
        public KaliteMaddeTanimiEkleCommandValidator()
        {
            RuleFor(x => x.Baslik).Must(b => KaliteMaddeTanimKurali.BaslikHatasi(b) == null)
                .WithMessage(x => KaliteMaddeTanimKurali.BaslikHatasi(x.Baslik)!);
            RuleFor(x => x.Aciklama).Must(a => KaliteMaddeTanimKurali.AciklamaHatasi(a) == null)
                .WithMessage(KaliteMaddeTanimKurali.AciklamaUzunMesaji);
        }
    }

    /// <summary>Madde tanımı düzenleme: ekleme kuralları ve geçerli kimlik.</summary>
    public class KaliteMaddeTanimiGuncelleCommandValidator : AbstractValidator<KaliteMaddeTanimiGuncelleCommand>
    {
        public KaliteMaddeTanimiGuncelleCommandValidator()
        {
            RuleFor(x => x.Id).GreaterThan(0).WithMessage(SandikKaliteMaddeKurali.GecersizMaddeMesaji);
            RuleFor(x => x.Baslik).Must(b => KaliteMaddeTanimKurali.BaslikHatasi(b) == null)
                .WithMessage(x => KaliteMaddeTanimKurali.BaslikHatasi(x.Baslik)!);
            RuleFor(x => x.Aciklama).Must(a => KaliteMaddeTanimKurali.AciklamaHatasi(a) == null)
                .WithMessage(KaliteMaddeTanimKurali.AciklamaUzunMesaji);
        }
    }

    public class KaliteMaddeTanimiKaldirCommandValidator : AbstractValidator<KaliteMaddeTanimiKaldirCommand>
    {
        public KaliteMaddeTanimiKaldirCommandValidator()
        {
            RuleFor(x => x.Id).GreaterThan(0).WithMessage(SandikKaliteMaddeKurali.GecersizMaddeMesaji);
        }
    }

    /// <summary>
    /// Sıralama isteğinin biçimi (boş değil, tekrarsız, en fazla 20); bütün aktif tanımları içerip içermediği handler'da
    /// aynı kuralla (<see cref="KaliteMaddeTanimKurali.SiralamaHatasi"/>) denetlenir.
    /// </summary>
    public class KaliteMaddeTanimlariSiralaCommandValidator : AbstractValidator<KaliteMaddeTanimlariSiralaCommand>
    {
        public KaliteMaddeTanimlariSiralaCommandValidator()
        {
            RuleFor(x => x.TanimIdleri).Must(KaliteMaddeTanimKurali.SiralamaBicimiGecerli)
                .WithMessage(KaliteMaddeTanimKurali.SiralamaMesaji);
        }
    }
}
