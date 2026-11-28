namespace _3K.Application.Features.UcKIslemleri.DTOs
{
    using _3K.Application.Common.DTOs;

    public class UcKUrunDto
    {
        public int CekiSatiriId { get; set; }
        public int? SandikIcerikId { get; set; }
        /// <summary>Satırın sandığı; ürün bilgisi (seri no, SKT, lot) bu sandık ve içerik üzerinden kaydedilir.</summary>
        public int? SandikId { get; set; }
        /// <summary>Seçili sandık satırının kalıcı ürün bilgisi (seri no, SKT, lot); işlem açıklamasından bağımsızdır.</summary>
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
        public decimal IstenenAdet { get; set; }
        public int BirimId { get; set; }
        public string Birim { get; set; } = string.Empty;

        // Grid tarafı (read-only)
        public int GridDurumuId { get; set; }
        public string GridDurumuMetni { get; set; } = string.Empty;
        public decimal GridGelenAdet { get; set; }
        public decimal ToplamGridGelenAdet { get; set; }
        public decimal TrafoSevkAdet { get; set; }
        public int GridSevkDurumuId { get; set; }
        public string GridSevkDurumuMetni { get; set; } = string.Empty;
        public decimal? GridSevkMiktari { get; set; }
        /// <summary>
        /// Grid durum enumundan bağımsız olarak, halen teslim alınabilecek aktif bir
        /// Grid sevk partisinin bulunup bulunmadığını gösterir.
        /// </summary>
        public bool AktifGridSevkPartisiTeslimeAcikMi { get; set; }
        /// <summary>Aktif Grid sevk partisinde 3K tarafından henüz karşılanmamış miktardır.</summary>
        public decimal AktifGridSevkPartisiKalanMiktari { get; set; }
        /// <summary>
        /// Normal aktif parti kalanı sıfır olsa da aynı sevkiyata bağlı Fazla Geldi
        /// işleminin mevcut iş kurallarına göre açık olduğunu gösterir.
        /// </summary>
        public bool AktifGridSevkPartisiFazlaTeslimeAcikMi { get; set; }
        /// <summary>Seçili sandıktan güvenle geri gönderilebilecek fiziksel Grid miktarıdır.</summary>
        public decimal GridGeriGonderilebilirMiktar { get; set; }
        /// <summary>Geri gönderimin mevcut sevk yaşam döngüsünü bozmadan uygulanabileceğini gösterir.</summary>
        public bool GridGeriGonderimeAcikMi { get; set; }
        // 3K tarafı
        public int UcKKarsilamaTipiId { get; set; }
        public string UcKKarsilamaTipiMetni { get; set; } = string.Empty;
        public decimal GelenMiktar { get; set; }
        public decimal ToplamUcKGelenMiktar { get; set; }
        public decimal KarsilananMiktar { get; set; }
        public decimal HataliMiktar { get; set; }
        public string? KaynakHedefProjeNo { get; set; }
        public int? GeriGonderilmeSebebiId { get; set; }
        public string? GeriGonderilmeSebebiMetni { get; set; }
        public decimal GeriGonderilenMiktar { get; set; }
        public string? UcKAciklama { get; set; }

        // Çapraz açıklama: Grid tarafının bu ürüne yazdığı açıklama (3K tarafı görür)
        public string? GridAciklama { get; set; }

        // Parçalı karşılama (Madde 2)
        public decimal StokKarsilanan { get; set; }
        public decimal ProjeKarsilanan { get; set; }
        public decimal ProjeGonderilen { get; set; }
        public decimal NetKullanilabilir { get; set; }
        public bool TransferZinciriVar { get; set; }
        public List<ProjeTransferZincirDto> TransferZinciri { get; set; } = new();
        public decimal TedarikciKarsilanan { get; set; }
        public decimal EksikMiktar { get; set; }

        // Hesaplanan
        public decimal Kalan { get; set; }
        public decimal ToplamKalanMiktar { get; set; }
        public decimal SandikAktarilanGiris { get; set; }
        public decimal SandikAktarilanCikis { get; set; }
        public string? SandikTransferOzeti { get; set; }
        public string KontrolUyari { get; set; } = string.Empty;
        public int GenelDurumId { get; set; }
        public string GenelDurumMetni { get; set; } = string.Empty;

        // Kalite & Süreç (read-only)
        public int? KaliteDurumId { get; set; }
        public string? KaliteDurumMetni { get; set; }
        public int? SurecDurumId { get; set; }
        public string? SurecDurumMetni { get; set; }

        public bool IsManuelEklenen { get; set; }

        /// <summary>
        /// Grid Nakliye: satırın aktif Grid sevk partisinin etkin kayıtları (hangi seferle / sefersiz). Parti satır
        /// düzeyindedir; çok sandıklı satırda her sandık satırı aynı listeyi taşır. Kayıt yoksa boş.
        /// </summary>
        public IReadOnlyList<_3K.Core.Models.GridSatirSeferi> AktifSevkSeferleri { get; set; } = [];
    }

    public class ProjeTransferZincirDto
    {
        public int Id { get; set; }
        public string Yon { get; set; } = string.Empty;
        public string KaynakProjeNo { get; set; } = string.Empty;
        public string HedefProjeNo { get; set; } = string.Empty;
        public string BarkodNo { get; set; } = string.Empty;
        public string UrunAdi { get; set; } = string.Empty;
        public decimal Miktar { get; set; }
        public string TransferTipi { get; set; } = string.Empty;
        public string Durum { get; set; } = string.Empty;
        public int? ParentTransferId { get; set; }
        public int? RootTransferId { get; set; }
        public int ZincirSeviyesi { get; set; }
        public string? Aciklama { get; set; }
        public DateTime Tarih { get; set; }
    }
}


