namespace _3K.Application.Features.SandikIslemleri.DTOs
{
    /// <summary>
    /// Tekil/toplu kalite onayının sonucu: bu istekle onaylanan ve zaten geçerli onayı olduğu için atlanan sandık sayısı.
    /// </summary>
    public sealed class SandikKaliteOnaySonucDto
    {
        public int OnaylananSayisi { get; init; }
        public int ZatenOnayliSayisi { get; init; }
    }

    /// <summary>
    /// Sandığın kalite onayı geçmişi (en yeni önce, en fazla <c>SandikKaliteOnayKurali.GecmisEnFazlaKayit</c>).
    /// <see cref="GecerliOnayVar"/> sınırdan bağımsız olarak sandığın açık kaydından hesaplanır.
    /// </summary>
    public sealed class SandikKaliteOnayGecmisiDto
    {
        public int SandikId { get; init; }
        public string SandikNo { get; init; } = string.Empty;
        public bool GecerliOnayVar { get; init; }
        public List<SandikKaliteOnayGecmisKaydiDto> Kayitlar { get; init; } = [];
    }

    /// <summary>
    /// Tek kalite onayı kaydı. <see cref="DurumId"/> <c>SandikKaliteOnayGecmisDurumu</c> (1 Geçerli, 2 Kaldırıldı, 3 Düştü);
    /// <see cref="KaldirmaTuruId"/> <c>SandikKaliteOnayKaldirmaTuru</c> sayısıdır. Kaldıran kullanıcı kayıtlı değilse (arka
    /// plan işi) ya da bulunamazsa <see cref="KaldiranAdi"/> boştur.
    /// </summary>
    public sealed class SandikKaliteOnayGecmisKaydiDto
    {
        public int Id { get; init; }
        public string OnaylayanAdi { get; init; } = string.Empty;
        public DateTime OnayTarihi { get; init; }
        public DateTime? KapanmaTarihi { get; init; }
        public int DurumId { get; init; }
        public string? KaldiranAdi { get; init; }
        public DateTime? KaldirmaTarihi { get; init; }
        public int? KaldirmaTuruId { get; init; }
        public string? KaldirmaGerekcesi { get; init; }
    }
}
