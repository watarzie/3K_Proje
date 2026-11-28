namespace _3K.Application.Features.GridIslemleri.DTOs
{
    using _3K.Application.Common.DTOs;

    public class GridUrunDto
    {
        public int CekiSatiriId { get; set; }
        public int? SandikIcerikId { get; set; }
        /// <summary>Satırın sandığı; ürün bilgisi bu sandık ve içerik üzerinden kaydedilir (3K listesiyle aynı).</summary>
        public int? SandikId { get; set; }
        /// <summary>Sandık satırının kalıcı ürün bilgisi (seri no, SKT, lot); 3K listesindekiyle aynı alandır.</summary>
        public string? UrunBilgisi { get; set; }
        public bool IsSahaManuelSandikIcerigi { get; set; }
        public int? KaynakCekiSatiriId { get; set; }
        public string? KaynakProjeNo { get; set; }
        public string? KaynakSandikNo { get; set; }
        public int? KaynakSiraNo { get; set; }
        public List<SahaTamamlamaIzDto> SahaTamamlamalari { get; set; } = new();
        public bool SahaAktarildiMi { get; set; }
        public decimal SahaAktarilanMiktar { get; set; }
        public int SiraNo { get; set; }
        public string BarkodNo { get; set; } = string.Empty;
        public string? OlcuResmiPozNo { get; set; }
        public string Aciklama { get; set; } = string.Empty;
        /// <summary>Tek satırda güncel çeki miktarı, çoklu sandık dağılımında satırın tahsis payıdır. Fiziksel tahsis için SandikMiktari kullanılır.</summary>
        public decimal IstenenAdet { get; set; }
        public int BirimId { get; set; }
        public string Birim { get; set; } = string.Empty;
        public string SandikNo { get; set; } = string.Empty;
        public int? SandikDurumId { get; set; }
        public string? SandikDurumMetni { get; set; }
        public bool SandikSevkEdildiMi { get; set; }
        /// <summary>Ana çeki satırındaki proje toplamıdır.</summary>
        public decimal AnaIstenenAdet { get; set; }
        /// <summary>İlk miktar düzenlemesinden önceki değer; null ise kayıtlı miktar düzenlemesi yoktur. Hesaplamalarda kullanılmaz.</summary>
        public decimal? OrijinalIstenenAdet { get; set; }
        /// <summary>Bu sandık içeriğine tahsis edilen miktardır.</summary>
        public decimal SandikMiktari { get; set; }
        public bool SandikBazliDagitim { get; set; }

        // Grid tarafı
        public int GridDurumuId { get; set; }
        public string GridDurumuMetni { get; set; } = string.Empty;
        public decimal GridGelenAdet { get; set; }
        public decimal ToplamGridGelenAdet { get; set; }
        public decimal TrafoSevkAdet { get; set; }
        public int GridSevkDurumuId { get; set; }
        public string GridSevkDurumuMetni { get; set; } = string.Empty;
        public decimal? GridSevkMiktari { get; set; }
        public decimal YenidenSevkGerekliAdet { get; set; }
        /// <summary>Backend iş kuralına göre önceki aktif parti kapandıktan sonra yeni bir Grid sevk partisi açılabilir.</summary>
        public bool GridYenidenSevkEdilebilirMi { get; set; }
        /// <summary>Yeni sevk partisinin ana çeki satırı düzeyindeki azami miktarıdır.</summary>
        public decimal GridYenidenSevkUstSiniri { get; set; }
        public DateTime? GridSevkTarihi { get; set; }
        public string? GridAciklama { get; set; }
        public decimal GridEksikMiktar { get; set; }

        // Parçalı karşılama (Madde 2)
        public decimal StokKarsilanan { get; set; }
        public decimal ProjeKarsilanan { get; set; }
        public decimal ProjeGonderilen { get; set; }
        public decimal NetKullanilabilir { get; set; }
        public decimal TedarikciKarsilanan { get; set; }
        public decimal EksikMiktar { get; set; }
        public decimal KalanMiktar { get; set; }
        public decimal ToplamKalanMiktar { get; set; }
        public decimal SandikAktarilanGiris { get; set; }
        public decimal SandikAktarilanCikis { get; set; }
        public string? SandikTransferOzeti { get; set; }

        // 3K tarafı (read-only)
        public int UcKDurumuId { get; set; }
        public string UcKDurumuMetni { get; set; } = string.Empty;
        public decimal GelenMiktar { get; set; }
        public decimal ToplamUcKGelenMiktar { get; set; }
        public decimal GeriGonderilenMiktar { get; set; }
        public int? GeriGonderilmeSebebiId { get; set; }
        public string? GeriGonderilmeSebebiMetni { get; set; }
        public string? KaynakHedefProjeNo { get; set; }

        // Çapraz açıklama: 3K tarafının bu ürüne yazdığı açıklama (Grid tarafı görür)
        public string? UcKAciklama { get; set; }

        // Genel
        public int GenelDurumId { get; set; }
        public string GenelDurumMetni { get; set; } = string.Empty;

        // Kalite & Süreç
        public int? KaliteDurumId { get; set; }
        public string? KaliteDurumMetni { get; set; }
        public int? SurecDurumId { get; set; }
        public string? SurecDurumMetni { get; set; }

        /// <summary>
        /// Grid Nakliye: satırın aktif Grid sevk partisinin etkin kayıtları (hangi seferle / sefersiz). Parti satır
        /// düzeyindedir; çok sandıklı satırda her sandık satırı aynı listeyi taşır. Kayıt yoksa boş.
        /// </summary>
        public IReadOnlyList<_3K.Core.Models.GridSatirSeferi> AktifSevkSeferleri { get; set; } = [];
    }
}


