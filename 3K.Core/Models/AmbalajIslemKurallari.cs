using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Bir ambalaj kaydında yapılmak istenen değişiklik. Kayıt değişiklik öncesi hâlidir;
/// yalnız istenen alanlar doldurulur.
/// </summary>
public sealed record AmbalajKayitDegisikligi(AmbalajUretimKaydi Kayit, bool FormuVar, bool FinansaBagli)
{
    /// <summary>
    /// Finans kaleminin iptal edilmiş PO dahil herhangi bir PO (ve dolayısıyla fatura) geçmişi var mı? Aktif bağ
    /// <see cref="FinansaBagli"/>'dır; geçmiş, fiyat snapshot'ının kilitlendiğini gösterir.
    /// </summary>
    public bool PoGecmisiVar { get; init; }
    public AmbalajUretimDurumu? HedefDurum { get; init; }
    /// <summary>Plan kaydında kaynaklı kaydın yeni üretim seçimi.</summary>
    public bool? HedefUretimSecimi { get; init; }
    /// <summary>Ambalaj kararında kaydın yeni dahil/haric durumu.</summary>
    public bool? HedefAmbalajaDahil { get; init; }
    /// <summary>Kaydın projesi tamamlanmış mı; yalnız haric kaydı dahil etmede kullanılır.</summary>
    public bool ProjeTamamlandi { get; init; }
    public bool PartiDegisiyor { get; init; }
    public bool VeriDegisiyor { get; init; }
    public bool Siliniyor { get; init; }
}

/// <summary>
/// Değişikliklerin gerektirdiği ek yazma izni (yalnız kritik işlem kodu) ve yaşam döngüsü kapıları. İleri durum geçişi,
/// tamamlama ve dahil/hariç kararı isteğin sekme W izniyle yapılır; ek izin yalnız kritik işlemde istenir.
/// </summary>
public sealed class AmbalajIslemGereksinimi
{
    private readonly List<string> _yetkiler = [];

    /// <summary>İsteğin sekme iznine ek olarak gereken yazma izinleri (kritik işlemde <see cref="YetkiKodlari.Ambalaj.KritikIslem"/>).</summary>
    public IReadOnlyList<string> Yetkiler => _yetkiler;
    /// <summary>Kritik işlem gerekçe ister, kritik işlem iznini gerektirir ve kayıt geçmişine yazılır.</summary>
    public bool Kritik { get; private set; }
    /// <summary>Kayıt ilk üretim formu oluşturulmadan ilerletilemez.</summary>
    public bool IlkFormGerekli { get; private set; }
    /// <summary>İzin veya gerekçeyle aşılamayan iş kuralı engeli (409).</summary>
    public string? Engel { get; private set; }

    internal void KritikIslemIste()
    {
        if (!_yetkiler.Contains(YetkiKodlari.Ambalaj.KritikIslem))
            _yetkiler.Add(YetkiKodlari.Ambalaj.KritikIslem);
        Kritik = true;
    }

    internal void IlkFormIste() => IlkFormGerekli = true;

    internal void Engelle(string mesaj) => Engel ??= mesaj;
}

/// <summary>
/// Ambalaj üretim kaydındaki durum, seçim, karar, veri ve silme değişikliklerinden hangilerinin kritik olduğunu
/// (kritik işlem izni, gerekçe ve kayıt geçmişi) ve hangi yaşam döngüsü kapılarının uygulanacağını belirler.
/// </summary>
public static class AmbalajIslemKurallari
{
    public static void Degerlendir(AmbalajKayitDegisikligi degisiklik, AmbalajIslemGereksinimi gereksinim)
    {
        var kayit = degisiklik.Kayit;
        if (degisiklik.HedefDurum is { } hedef && hedef != kayit.UretimDurumu)
        {
            // A7: üretimi plana geri alma engelleri tamamlanma engelinden önce söylenir (ilk engel mesajdır).
            if (AmbalajUretimGeriAlmaKurali.Engel(degisiklik, hedef) is { } geriAlmaEngeli)
                gereksinim.Engelle(AmbalajUretimGeriAlmaKurali.Mesaj(kayit, geriAlmaEngeli));
            // Özel sandıkta üretim formu yoktur; ilerlemesi "Finansa aktar" (üretime alındı) ile açılır.
            if (hedef != AmbalajUretimDurumu.Planlandi && !degisiklik.FormuVar && !kayit.BagimsizKayitMi)
                gereksinim.IlkFormIste();
            // İleri geçiş ve tamamlama isteğin sekme W izniyle yapılır; geri alma kritiktir.
            if (hedef < kayit.UretimDurumu)
                gereksinim.KritikIslemIste();
            if (kayit.UretimDurumu == AmbalajUretimDurumu.Tamamlandi)
            {
                gereksinim.KritikIslemIste();
                // A3/§3.3: finans kalemi PO'ya (ve dolayısıyla faturaya) bağlanmış üretim geri alınamaz.
                if (degisiklik.FinansaBagli)
                    gereksinim.Engelle(
                        $"{kayit.SandikNo} numaralı sandığın finans kalemi PO veya faturaya bağlı olduğu için tamamlanan üretim geri alınamaz.");
            }
        }

        var uretimSecimiDegisiyor = degisiklik.HedefUretimSecimi is { } secim &&
            kayit.KaynakKayitId.HasValue && kayit.UretimeAlindi != secim;
        if (uretimSecimiDegisiyor && degisiklik.FormuVar)
            gereksinim.KritikIslemIste();

        var kararDegisiyor = degisiklik.HedefAmbalajaDahil is { } dahil && dahil != kayit.AmbalajaDahil;
        if (kararDegisiyor)
        {
            // Dahil/hariç kararı isteğin sekme W izniyle verilir; formdan sonra ya da tamamlanan projeye ekleme kritiktir.
            if (degisiklik.FormuVar)
                gereksinim.KritikIslemIste();
            if (!kayit.AmbalajaDahil && kayit.ProjeId.HasValue && degisiklik.ProjeTamamlandi)
                gereksinim.KritikIslemIste();
        }

        // Form, tamamlanma veya aktif sipariş bağı olan kaydın verisi değişiyorsa kritik düzeltmedir.
        var veriDegisiyor = degisiklik.VeriDegisiyor || kararDegisiyor || degisiklik.PartiDegisiyor;
        if (veriDegisiyor && (degisiklik.FormuVar || kayit.UretimDurumu == AmbalajUretimDurumu.Tamamlandi || degisiklik.FinansaBagli))
            gereksinim.KritikIslemIste();

        if (degisiklik.Siliniyor)
            gereksinim.KritikIslemIste();
    }

    /// <summary>Tamamlanmış projeye yeni kayıt eklemek kritik işlemdir.</summary>
    public static void TamamlanmisProjeyeEkleme(AmbalajIslemGereksinimi gereksinim) =>
        gereksinim.KritikIslemIste();

    /// <summary>
    /// A8: tamamlanan kaydın ölçülerini sandıktan güncellemek her zaman kritik düzeltmedir (Üretim sekmesi W'ye ek
    /// kritik işlem izni, gerekçe ve kayıt geçmişi).
    /// </summary>
    public static void TamamlananOlcuGuncelleme(AmbalajIslemGereksinimi gereksinim) =>
        gereksinim.KritikIslemIste();
}

/// <summary>
/// A7 "Üretimi geri al" (Üretimde → Planlandı) engelleri. Tekil durum değişikliği ve proje bazında toplu geri alma
/// aynı kuralı kullanır: tamamlanmış kayıt önce "Tamamlanmayı geri al" (A3) ile üretime döner; finans kaleminin
/// iptal edilmiş PO dahil herhangi bir PO/fatura geçmişi varsa geri alma yapılmaz, düzeltme Finans'ta yapılır.
/// </summary>
public static class AmbalajUretimGeriAlmaKurali
{
    /// <summary>Kayıt tamamlanmış; önce tamamlanma geri alınmalı.</summary>
    public const string Tamamlandi = "Tamamlandi";
    /// <summary>Finans kaleminin PO/fatura geçmişi var.</summary>
    public const string PoGecmisi = "PoGecmisi";

    /// <summary>İstenen durum değişikliği üretimi plana geri almak mı?</summary>
    public static bool GeriAlmaMi(AmbalajUretimKaydi kayit, AmbalajUretimDurumu hedef) =>
        hedef == AmbalajUretimDurumu.Planlandi && kayit.UretimDurumu != AmbalajUretimDurumu.Planlandi;

    /// <summary>Geri almayı engelleyen ilk neden (<see cref="Tamamlandi"/>, <see cref="PoGecmisi"/>) ya da null.</summary>
    public static string? Engel(AmbalajKayitDegisikligi degisiklik, AmbalajUretimDurumu hedef)
    {
        if (!GeriAlmaMi(degisiklik.Kayit, hedef)) return null;
        if (degisiklik.Kayit.UretimDurumu == AmbalajUretimDurumu.Tamamlandi) return Tamamlandi;
        return degisiklik.PoGecmisiVar ? PoGecmisi : null;
    }

    /// <summary>Tek kayıt için kullanıcı mesajı.</summary>
    public static string Mesaj(AmbalajUretimKaydi kayit, string neden) => neden == Tamamlandi
        ? $"{kayit.SandikNo} numaralı sandığın üretimi tamamlanmış; doğrudan plana geri alınamaz. Önce \"Tamamlanmayı geri al\" " +
          "ile üretimde durumuna alın."
        : $"{kayit.SandikNo} numaralı sandığın finans kaleminin PO/fatura geçmişi olduğu için üretim geri alınamaz; " +
          "düzeltmeyi Finans'ta yapın.";
}
