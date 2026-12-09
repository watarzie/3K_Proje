using FluentValidation;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Core.Helpers;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Validators
{
    /// <summary>Günlük Sandık Takibi özeti: tarih boş ya da bugün veya öncesi (2000'den sonra); proje boş ya da pozitif.</summary>
    public class GunlukSandikTakibiOzetQueryValidator : AbstractValidator<GunlukSandikTakibiOzetQuery>
    {
        public GunlukSandikTakibiOzetQueryValidator()
        {
            RuleFor(x => x.Tarih).GunlukSandikTarihi();
            RuleFor(x => x.ProjeId).GunlukSandikProjesi();
        }
    }

    /// <summary>Günlük Sandık Takibi listesi: özetin kuralları ve geçerli liste (1 kapanan, 2 onay alan, 3 bekleyen).</summary>
    public class GunlukSandikTakibiListeQueryValidator : AbstractValidator<GunlukSandikTakibiListeQuery>
    {
        public GunlukSandikTakibiListeQueryValidator()
        {
            RuleFor(x => x.Tarih).GunlukSandikTarihi();
            RuleFor(x => x.ProjeId).GunlukSandikProjesi();
            RuleFor(x => x.Liste)
                .Must(GunlukSandikTakibiKurali.ListeGecerliMi)
                .WithMessage(GunlukSandikTakibiKurali.GecersizListeMesaji);
        }
    }

    /// <summary>Günlük Sandık Takibi raporu: özetin kuralları ve biçim "pdf" ya da "excel".</summary>
    public class GunlukSandikTakibiRaporQueryValidator : AbstractValidator<GunlukSandikTakibiRaporQuery>
    {
        public GunlukSandikTakibiRaporQueryValidator()
        {
            RuleFor(x => x.Tarih).GunlukSandikTarihi();
            RuleFor(x => x.ProjeId).GunlukSandikProjesi();
            RuleFor(x => x.Format)
                .Must(f => SevkiyatRaporBicimleri.Coz(f) != null)
                .WithMessage("Rapor biçimi pdf veya excel olmalıdır.");
        }
    }

    /// <summary>Günlük Sandık Takibi kalite detayı: geçerli (pozitif) sandık kimliği.</summary>
    public class GetGunlukSandikKaliteDetayiQueryValidator : AbstractValidator<GetGunlukSandikKaliteDetayiQuery>
    {
        public GetGunlukSandikKaliteDetayiQueryValidator()
        {
            RuleFor(x => x.SandikId).GreaterThan(0).WithMessage("Geçerli bir sandık seçin.");
        }
    }

    /// <summary>
    /// Günlük Sandık Takibi isteklerinin ortak süzgeç kuralları (özet, liste ve rapor aynı tarih ve proje kuralını kullanır;
    /// kural tek yerde kalır, mesaj Core'daki <see cref="GunlukSandikTakibiKurali"/>'ndan gelir).
    /// </summary>
    internal static class GunlukSandikTakibiKuralUzantilari
    {
        /// <summary>Tarih boş (bugün) ya da bugün veya öncesi ve 2000'den sonra; mesaj <see cref="GunlukSandikTakibiKurali.TarihHatasi"/>'ndan.</summary>
        public static void GunlukSandikTarihi<T>(this IRuleBuilderInitial<T, DateTime?> kural) =>
            kural
                .Must(t => GunlukSandikTakibiKurali.TarihHatasi(t, TurkeyTime.Now) == null)
                .WithMessage((_, t) => GunlukSandikTakibiKurali.TarihHatasi(t, TurkeyTime.Now) ?? GunlukSandikTakibiKurali.GecersizTarihMesaji);

        /// <summary>Proje boş (görünen bütün projeler) ya da pozitif kimlik.</summary>
        public static void GunlukSandikProjesi<T>(this IRuleBuilderInitial<T, int?> kural) =>
            kural
                .Must(id => id is null or > 0)
                .WithMessage(GunlukSandikTakibiKurali.GecersizProjeMesaji);
    }
}
