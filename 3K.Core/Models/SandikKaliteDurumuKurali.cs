using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Sandığın kalite durumu (C-21) ve "kalite onayı bekliyor" tanımı. Durum saklanmaz; sandık listesi, kalite penceresi,
    /// Günlük Sandık Takibi listeleri ve raporu aynı fonksiyonlarla hesaplar. Bekleyen sayacının SQL karşılığı
    /// <c>GunlukSandikTakibiSorgulari.BekliyorIfadesi</c>'dir; eşdeğerliği PostgreSQL testiyle sabitlenir.
    /// </summary>
    public static class SandikKaliteDurumuKurali
    {
        public const string OnayEngeliMesaji = "Uygun olmayan kontrol maddesi olan sandık onaylanamaz; önce maddeyi düzeltin.";

        /// <summary>
        /// Kalite durumu:
        /// <list type="bullet">
        /// <item>Sandık Kapandı ya da Sevk Edildi değilse (açık sandık) durum yoktur.</item>
        /// <item>Geçerli onay varsa Onaylandı.</item>
        /// <item>Sevk Edildi ve onaysızsa Onaysız sevk edildi (S-11): onay beklemez, sevkli sandığa yeni sonuç verilmez.</item>
        /// <item>Kapandı ve en az bir geçerli aktif madde Uygun değilse Düzeltme Bekliyor, değilse Onay Bekliyor.</item>
        /// </list>
        /// </summary>
        /// <param name="gecerliUygunsuzAktifSayisi">Geçerli Uygun değil AKTİF madde sayısı (pasif tanımın kaydı sayılmaz).</param>
        public static SandikKaliteDurumu? Hesapla(int sandikDurumId, bool gecerliOnayVar, int gecerliUygunsuzAktifSayisi)
        {
            if (sandikDurumId is not ((int)SandikDurum.Kapandi or (int)SandikDurum.Sevkedildi))
                return null;
            if (gecerliOnayVar)
                return SandikKaliteDurumu.Onaylandi;
            if (sandikDurumId == (int)SandikDurum.Sevkedildi)
                return SandikKaliteDurumu.OnaysizSevkEdildi;
            return gecerliUygunsuzAktifSayisi > 0 ? SandikKaliteDurumu.DuzeltmeBekliyor : SandikKaliteDurumu.OnayBekliyor;
        }

        /// <summary>
        /// Sandık kalite onayı bekliyor mu: durumu Kapandı (sevk edilmemiş) ve geçerli onayı yok. Düzeltme Bekliyor sandık da
        /// bekler; açılıp yeniden kapanmış (bayat onaylı) sandık da bekler. Günlük takibin Bekleyen listesi ve sayacı bu
        /// tanımdır.
        /// </summary>
        public static bool BekliyorMu(int sandikDurumId, bool gecerliOnayVar) =>
            sandikDurumId == (int)SandikDurum.Kapandi && !gecerliOnayVar;

        /// <summary>
        /// Kapanıştan şimdiye geçen tam dakika; kapanma tarihi bilinmiyorsa (eski kapanış) boş. Saat geri alınmış gibi
        /// görünen kayıtta eksi süre yazılmaz.
        /// </summary>
        public static int? BeklemeDakikasi(DateTime? kapanmaTarihi, DateTime simdi) =>
            kapanmaTarihi is { } kapanma ? (int)Math.Max(0, Math.Floor((simdi - kapanma).TotalMinutes)) : null;

        /// <summary>Tekil onayın ve "Onayı tamamla"nın reddi: geçerli aktif Uygun değil madde varsa sandık onaylanamaz (C-21).</summary>
        public static string? OnayEngeli(int gecerliUygunsuzAktifSayisi) =>
            gecerliUygunsuzAktifSayisi > 0 ? OnayEngeliMesaji : null;

        /// <summary>Toplu onayın reddi (ya hep ya hiç); <c>issues</c> uygunsuz maddeli sandıkların numaralarıdır.</summary>
        public static string TopluOnayEngeliMesaji(int sandikSayisi) =>
            $"Seçimdeki {sandikSayisi} sandıkta uygun olmayan kontrol maddesi var; hiçbir sandık onaylanmadı.";

        /// <summary>Ekran ve raporda kalite durumu metni; durum yoksa sandık açıktır.</summary>
        public static string Etiket(SandikKaliteDurumu? durum) => durum switch
        {
            SandikKaliteDurumu.OnayBekliyor => "Onay bekliyor",
            SandikKaliteDurumu.DuzeltmeBekliyor => "Düzeltme bekliyor",
            SandikKaliteDurumu.Onaylandi => "Onaylandı",
            SandikKaliteDurumu.OnaysizSevkEdildi => "Onaysız sevk edildi",
            null => "Sandık açık",
            _ => "Bilinmiyor"
        };

        /// <summary>Raporda madde sonucu metni; sonuç yoksa madde kontrol edilmemiştir.</summary>
        public static string SonucEtiketi(SandikKaliteMaddeSonucu? sonuc) => sonuc switch
        {
            SandikKaliteMaddeSonucu.Uygun => "Uygun",
            SandikKaliteMaddeSonucu.UygunDegil => "Uygun değil",
            null => "Kontrol edilmedi",
            _ => "Bilinmiyor"
        };

        /// <summary>Raporda onay kaydının bugünkü durumu metni (<see cref="SandikKaliteOnayKurali.GecmisDurumu"/>).</summary>
        public static string OnayKaydiEtiketi(SandikKaliteOnayGecmisDurumu durum) => durum switch
        {
            SandikKaliteOnayGecmisDurumu.Gecerli => "Geçerli",
            SandikKaliteOnayGecmisDurumu.Kaldirildi => "Kaldırıldı",
            SandikKaliteOnayGecmisDurumu.Dustu => "Düştü",
            _ => "Bilinmiyor"
        };
    }
}
