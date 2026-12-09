namespace _3K.Core.Enums
{
    /// <summary>
    /// Sandığın kalite durumu (C-21). Saklanmaz; <c>SandikKaliteDurumuKurali.Hesapla</c> ile sandığın durumundan, geçerli
    /// onaydan ve geçerli uygunsuz maddelerden hesaplanır. Açık (Boş / Hazırlanıyor) sandıkta durum yoktur. API sözleşmesi
    /// sayıdır, sayılar değiştirilmez.
    /// </summary>
    public enum SandikKaliteDurumu
    {
        /// <summary>Kapandı, geçerli onay yok ve uygunsuz madde yok.</summary>
        OnayBekliyor = 1,

        /// <summary>Kapandı, geçerli onay yok ve en az bir geçerli aktif madde Uygun değil.</summary>
        DuzeltmeBekliyor = 2,

        /// <summary>Kapandı ya da Sevk Edildi ve geçerli kalite onayı var.</summary>
        Onaylandi = 3,

        /// <summary>Sevk Edildi ama geçerli kalite onayı yok (onay beklemez; sevk edilmiş sandığa yeni sonuç verilmez).</summary>
        OnaysizSevkEdildi = 4
    }
}
