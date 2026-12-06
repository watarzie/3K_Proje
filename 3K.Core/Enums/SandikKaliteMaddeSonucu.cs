namespace _3K.Core.Enums
{
    /// <summary>
    /// Kalite kontrol maddesinin sonucu (C-21; <c>SandikKaliteKontrolMaddeleri.Sonuc</c>). Uygun değil sonucu uygunsuzluk
    /// açıklaması taşır. API sözleşmesi sayıdır, sayılar değiştirilmez.
    /// </summary>
    public enum SandikKaliteMaddeSonucu
    {
        /// <summary>Madde kontrol edildi ve uygun bulundu; bütün aktif maddeler Uygun olunca kalite onayı yazılır.</summary>
        Uygun = 1,

        /// <summary>Madde uygun bulunmadı; sandık düzeltme bekler ve onaylanamaz.</summary>
        UygunDegil = 2
    }
}
