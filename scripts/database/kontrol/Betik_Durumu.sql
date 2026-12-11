-- =====================================================================================
-- Betik durumu (SALT OKUNUR): bu klasördeki betiklerden hangisi bağlı veritabanında uygulanmış?
--
-- Hiçbir şey değiştirmez. Canlıya alımdan önce 3K_Db düğümünden açılan sorgu penceresinde çalıştırın; UYGULANMAMIŞ
-- satırlar README sırasıyla uygulanır. Sütunlar: durum; kaynak ("kayıt" = betik "BetikKayitlari"na kendi satırını
-- yazmış, "iz" = kayıt yok ama betiğin bıraktığı kalıcı iz (kolon, tablo, menü düğümü) bulundu); kayit_tarihi.
-- Kayıt tablosu 34 numaralı betikle başladı; 22–29 kayıt yazmaz, izden tanınır. Tablo yoksa sorgu yine çalışır.
-- Satırlar bekleyen/ ve uygulandi/ klasörlerindeki bütün betikleri kapsar (geri-alma/ ve kontrol/ hariç).
-- 1–20 numaralı betikler canlıya uygulandı ve depodan kaldırıldı (da54f6f); burada yalnız depodaki betikler listelenir.
-- 21 boş kaldı (otomatik sahaya aktarım şema değişikliği gerektirmedi).
-- 22 numaralı betik kolonu ve tabloyu birlikte arar: biri eksikse UYGULANMAMIŞ görünür ve betik tekrar çalıştırılır.
-- 23 numaralı betik menü düğümünü (grid-saha-gorunumu) rotasız arar; ilk sürümün rotalı düğümü uygulanmamış sayılır.
-- 24 numaralı betik tabloyu (SandikDuzeltmeKayitlari) ve menü düğümünü (sevk-sonrasi-duzeltme) birlikte arar.
-- 25 numaralı betik ProjeFotografBaglantilari.Tur kolonunu, 26 numaralı betik menü düğümünü (barkod-urun-arama) rotasız
-- arar; ilk sürümün rotalı düğümü uygulanmamış sayılır.
-- 27 numaralı betik Sandiklar.KapanmaTarihi kolonunu, SandikDurumOlaylari ve LookupSandikAcilmaSebepleri tablolarını ve
-- menü düğümünü (sandik-acilis-istatistigi) birlikte arar.
-- 28 numaralı betik Kullanicilar.BasarisizGirisSayisi ve GirisKilitBitisTarihi kolonlarını birlikte arar.
-- 29 numaralı betik menü düğümünü (barkod-etiket) arar.
-- 30 numaralı betik Sandiklar.YukTuruId kolonunu ve LookupYukTurleri tablosunu birlikte arar.
-- 31 numaralı betik YuklemePlanYukleri ve EkipmanKonfigurasyonRevizyonlari tablolarını ve menü düğümünü
-- (yukleme-planlama) birlikte arar.
-- 32 numaralı betik YuklemePlanRevizyonlari.YerlesimJson kolonunu arar (kısıt aynı transaction'da eklenir).
-- 33 numaralı betik YuklemeOturumlari ve YuklemeOturumYukleri tablolarını ve menü düğümünü (arac-yukleme) arar.
-- 34 numaralı betik veri onarımıdır (S-27): sahada iptalle kapanacak Eksik Sevk Edildi normal proje kalmadıysa
-- uygulanmış görünür; UYGULANMAMIŞ ise onarılacak proje vardır. Seçim betiktekiyle aynıdır; biri değişirse öteki de
-- güncellenir (saha_iptal_* CTE'leri). 34 canlıda 11.11.2026'da kayıt bloğundan önceki sürümüyle çalıştı (kaynak "iz").
-- 35 numaralı betik veri onarımıdır (S-27 genişlemesi): sahada Grid İptal ya da Grid Kapandı ile kapanacak normal proje ve
-- bütün sandıkları sevkli Eksik Sevk Edildi saha/yedek proje kalmadıysa uygulanmış görünür (saha_kapanis_onarilacak).
-- 36 numaralı betik veri onarımıdır: sayaçları boş eski geri gönderim satırı (canlı Id 34371) onarılmış ya da durumu
-- değişmişse uygulanmış görünür (geri_gonderim_onarilacak; seçim betiktekiyle aynıdır).
-- 37 numaralı betik EkipmanTipleri.OtomatikSecimSirasi kolonunu arar (lowbed ailesi aynı transaction'da kurulur).
-- 38 numaralı betik AmbalajIcSandikSablonlari.Aktif kolonunu arar.
-- 39 numaralı betik FinansIsKayitlari.GrossKg kolonunu arar (NetKg ile aynı transaction'da eklenir).
-- 40 numaralı betik Araclar.Plaka ve Soforler.TcKimlikNoSifreli kolonlarını ve menü düğümünü (arac-sofor-tanimlari)
-- birlikte arar.
-- 41 numaralı betik GridSeferleri.SeferNo ve GridSevkKayitlari.PartiNo kolonlarını ve menü düğümünü (grid-seferleri)
-- birlikte arar.
-- 42 numaralı betik GridSeferleri.IrsaliyeNo ve GridSevkKayitlari.IrsaliyeSonrasiEklendi kolonlarını ve menü düğümünü
-- (grid-sefer-irsaliye) birlikte arar.
-- 43 numaralı betik SandikKaliteOnaylari.KaldirmaTuruId kolonunu ve menü düğümünü (sandik-kalite-onayi) birlikte arar.
-- 44 numaralı betik GridSeferleri.IslemAnahtari, GridSevkKayitlari.EklendigiRevizyonNo kolonlarını ve GridIrsaliyeEkleri
-- tablosunu birlikte arar (izin eklemez).
-- 45 numaralı betik menü düğümünü (grid-sandik-kapat) arar (şema değişikliği yoktur).
-- 46 numaralı betik SandikMalzemeKullanimlari.MalzemeAdi kolonunu ve menü düğümünü (sandik-malzeme-kullanimi) birlikte arar.
-- 47 numaralı betik menü düğümünü (uck-saha-gorunumu) arar (şema değişikliği yoktur).
-- 48 numaralı betik ProjeMuduruYazilislari.AdAnahtari ve Projeler.ProjeMuduruKullaniciId kolonlarını ve iki menü düğümünü
-- (proje-tum-projeler, proje-mudurleri) birlikte arar.
-- 49 numaralı betik SandikKaliteKontrolMaddeleri.MaddeTanimId ve KaliteKontrolMaddeTanimlari.AktifMi kolonlarını ve
-- sandik-kalite-maddeleri düğümünü arar (geri doldurma aynı transaction'da).
-- 50 numaralı betik SandikKaliteKontrolMaddeleri.Sonuc kolonunu ve gunluk-sandik-takibi düğümünü arar.
-- 53 numaralı betik FinansIsKayitlari.M3FiyatBasamagi kolonunu arar (veri ataması aynı transaction'da).
-- 54 numaralı betik FinansIsKayitlari.SatirYuvarlamaFarki kolonunu arar (fark dağıtımı aynı transaction'da).
-- 55 numaralı betik menü düğümünü (onay-gecmisi-tumu) arar (şema değişikliği yoktur).
-- Yeni betik eklenince buraya satır eklenir (CanliyaAlimBetikleriTests dosya listesiyle karşılaştırır); betiğin sonunda
-- README'deki "Betik kaydı" bloğu bulunur. İz satırı yine yazılır: kayıt bloğundan önce elle uygulanmış veritabanı için.
-- =====================================================================================
WITH kolon(tablo, ad) AS (SELECT table_name, column_name FROM information_schema.columns WHERE table_schema = 'public'),
-- Kayıt tablosu henüz yoksa boş okunur (to_regclass); varsa dinamik okunur, böylece sorgu her veritabanında çalışır.
kayit AS (
    SELECT x.ad, x.tarih
    FROM XMLTABLE('/table/row'
             PASSING CASE WHEN to_regclass('"BetikKayitlari"') IS NULL THEN '<table/>'::xml
                          ELSE query_to_xml('SELECT "BetikAdi" AS ad, "UygulamaTarihi" AS tarih FROM "BetikKayitlari"',
                                            false, false, '') END
             COLUMNS ad text PATH 'ad', tarih timestamp PATH 'tarih') x),
saha_iptal_aday AS (
    SELECT p."Id" AS proje_id FROM "Projeler" p
    WHERE p."ProjeTipiId" = 1 AND p."DurumId" = 6
      AND EXISTS (SELECT 1 FROM "Sandiklar" s WHERE s."ProjeId" = p."Id")
      AND NOT EXISTS (SELECT 1 FROM "Sandiklar" s WHERE s."ProjeId" = p."Id" AND (s."DurumId" <> 4 OR s."SevkiyatDuzeltmeAcikMi"))),
saha_iptal_kok AS (
    SELECT a.proje_id, cs."Id" AS satir_id,
           CASE WHEN cs."GridDurumuId" IN (12, 14) THEN 0
                WHEN (cs."HataliMiktar" > 0 OR cs."DurumId" = 21) AND k.ham <= 0 THEN 1
                ELSE GREATEST(k.ham, 0) END AS kalan
    FROM saha_iptal_aday a
    JOIN "Cekiler" c ON c."ProjeId" = a.proje_id
    JOIN "CekiSatirlari" cs ON cs."CekiId" = c."Id"
    CROSS JOIN LATERAL (SELECT cs."IstenenAdet" - cs."GelenMiktar" - cs."StokKarsilanan" - cs."ProjeKarsilanan"
                               - cs."TedarikciKarsilanan" + cs."ProjeGonderilen" - cs."TrafoSevkAdet" AS ham) k
    WHERE cs."KaynakCekiSatiriId" IS NULL),
saha_iptal_katki AS (
    SELECT x.kaynak_id, x.gerceklesen,
           CASE WHEN x.saha_grid = 12 THEN GREATEST(GREATEST(x.aktarilan, 0), x.gerceklesen) ELSE x.gerceklesen END AS kapanis,
           CASE WHEN x.saha_grid IN (12, 14) THEN GREATEST(GREATEST(x.aktarilan, 0), x.gerceklesen) ELSE x.gerceklesen END
               AS kapanis_kapandi_dahil
    FROM (
        SELECT k."KaynakCekiSatiriId" AS kaynak_id, k."Miktar" AS aktarilan, ss."GridDurumuId" AS saha_grid,
               CASE WHEN k."SevkiyatKapsamindaMi" AND k."Miktar" > 0
                    THEN LEAST(GREATEST(COALESCE(ic.konulan, 0), 0) + GREATEST(COALESCE(ss."TrafoSevkAdet", 0), 0), k."Miktar")
                    ELSE 0 END AS gerceklesen
        FROM "SahaAktarimKalemleri" k
        LEFT JOIN "CekiSatirlari" ss ON ss."Id" = k."SahaCekiSatiriId"
        LEFT JOIN LATERAL (SELECT SUM(si."KonulanAdet") AS konulan
                           FROM "SandikIcerikleri" si WHERE si."CekiSatiriId" = k."SahaCekiSatiriId") ic ON TRUE
        WHERE k."DurumId" NOT IN (6, 7) AND k."KaynakCekiSatiriId" IN (SELECT satir_id FROM saha_iptal_kok)
        UNION ALL
        SELECT cs."KaynakCekiSatiriId", cs."IstenenAdet", cs."GridDurumuId",
               CASE WHEN COALESCE(ic.sevkli, FALSE) AND cs."IstenenAdet" > 0
                    THEN LEAST(GREATEST(COALESCE(ic.konulan, 0), 0) + GREATEST(cs."TrafoSevkAdet", 0), cs."IstenenAdet")
                    ELSE 0 END
        FROM "CekiSatirlari" cs
        JOIN "Cekiler" c ON c."Id" = cs."CekiId"
        JOIN "Projeler" sp ON sp."Id" = c."ProjeId" AND sp."ProjeTipiId" = 2
        LEFT JOIN LATERAL (SELECT BOOL_OR(s."DurumId" = 4) AS sevkli,
                                  SUM(si."KonulanAdet") FILTER (WHERE s."DurumId" = 4) AS konulan
                           FROM "SandikIcerikleri" si JOIN "Sandiklar" s ON s."Id" = si."SandikId"
                           WHERE si."CekiSatiriId" = cs."Id") ic ON TRUE
        WHERE cs."KaynakCekiSatiriId" IN (SELECT satir_id FROM saha_iptal_kok)
          AND NOT EXISTS (SELECT 1 FROM "SahaAktarimKalemleri" d WHERE d."SahaCekiSatiriId" = cs."Id")) x),
saha_iptal_satir AS (
    SELECT ks.proje_id, ks.satir_id, ks.kalan,
           COALESCE(SUM(kt.gerceklesen), 0) AS gerceklesen, COALESCE(SUM(kt.kapanis), 0) AS kapanis,
           COALESCE(SUM(kt.kapanis_kapandi_dahil), 0) AS kapanis_kapandi_dahil
    FROM saha_iptal_kok ks LEFT JOIN saha_iptal_katki kt ON kt.kaynak_id = ks.satir_id
    GROUP BY ks.proje_id, ks.satir_id, ks.kalan),
-- 34: yalnız sahada Grid İptal.
saha_iptal_onarilacak AS (
    SELECT o.proje_id FROM saha_iptal_satir o
    GROUP BY o.proje_id
    HAVING BOOL_AND(o.kalan <= o.kapanis) AND BOOL_OR(o.kalan > o.gerceklesen)),
-- 35: sahada Grid İptal ya da Grid Kapandı (normal projeler) + bütün sandıkları sevkli Eksik Sevk Edildi saha/yedek.
saha_kapanis_onarilacak AS (
    SELECT o.proje_id FROM saha_iptal_satir o
    GROUP BY o.proje_id
    HAVING BOOL_AND(o.kalan <= o.kapanis_kapandi_dahil) AND BOOL_OR(o.kalan > o.gerceklesen)
    UNION ALL
    SELECT p."Id" FROM "Projeler" p
    WHERE p."ProjeTipiId" IN (2, 3) AND p."DurumId" = 6
      AND EXISTS (SELECT 1 FROM "Sandiklar" s WHERE s."ProjeId" = p."Id")
      AND NOT EXISTS (SELECT 1 FROM "Sandiklar" s WHERE s."ProjeId" = p."Id" AND (s."DurumId" <> 4 OR s."SevkiyatDuzeltmeAcikMi"))),
-- 36: sayaçları boş eski geri gönderim (yalnız canlı Id 34371).
geri_gonderim_onarilacak AS (
    SELECT cs."Id" FROM "CekiSatirlari" cs
    WHERE cs."Id" = 34371 AND cs."UcKDurumuId" = 12 AND cs."GridSevkDurumuId" = 4
      AND cs."YenidenSevkGerekliAdet" > 0 AND COALESCE(cs."GridSevkMiktari", 0) > 0
      AND cs."AktifGridSevkKarsilananMiktari" IS NULL AND cs."AktifGridSevkPartisiErkenSonuclandirildiMi" IS NULL
      AND NOT EXISTS (SELECT 1 FROM "SandikIcerikleri" si
                      WHERE si."CekiSatiriId" = cs."Id" AND si."AktifGridSevkKarsilananMiktari" IS NOT NULL)
      AND NOT EXISTS (SELECT 1 FROM "SandikIcerikleri" si JOIN "Sandiklar" s ON s."Id" = si."SandikId"
                      WHERE si."CekiSatiriId" = cs."Id" AND s."DurumId" = 4))
SELECT t.sira, t.betik,
       CASE WHEN k.ad IS NOT NULL THEN 'uygulanmış'
            WHEN t.uygulandi IS NULL THEN 'tespit edilemez'
            WHEN t.uygulandi THEN 'uygulanmış'
            ELSE 'UYGULANMAMIŞ' END AS durum,
       CASE WHEN k.ad IS NOT NULL THEN 'kayıt' WHEN t.uygulandi THEN 'iz' ELSE '-' END AS kaynak,
       k.tarih AS kayit_tarihi
FROM (VALUES
    (22, '20261021_02_Sahadan_Sahaya_Tasima',       EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SahaAktarimlari' AND ad = 'IslemAnahtari')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SahaTasimaKalemleri' AND ad = 'KaynakCekiSatiriId')),
    (23, '20261023_01_Grid_Saha_Gorunumu_Yetkisi',  EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-saha-gorunumu' AND "Route" IS NULL)),
    (24, '20261023_02_Sevk_Sonrasi_Duzeltme',       EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SandikDuzeltmeKayitlari' AND ad = 'AcilisGoruntusu')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'sevk-sonrasi-duzeltme')),
    (25, '20261024_01_Proje_Baglanti_Turu',         EXISTS (SELECT 1 FROM kolon WHERE tablo = 'ProjeFotografBaglantilari' AND ad = 'Tur')),
    (26, '20261024_02_Barkod_Urun_Arama_Yetkisi',   EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'barkod-urun-arama' AND "Route" IS NULL)),
    (27, '20261024_03_Sandik_Acilis_Kapanis_Gecmisi', EXISTS (SELECT 1 FROM kolon WHERE tablo = 'Sandiklar' AND ad = 'KapanmaTarihi')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SandikDurumOlaylari' AND ad = 'Kaynak')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'LookupSandikAcilmaSebepleri' AND ad = 'Deger')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'sandik-acilis-istatistigi')),
    (28, '20261025_01_Giris_Kilidi',                EXISTS (SELECT 1 FROM kolon WHERE tablo = 'Kullanicilar' AND ad = 'BasarisizGirisSayisi')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'Kullanicilar' AND ad = 'GirisKilitBitisTarihi')),
    (29, '20261026_01_Barkod_Etiket_Yetkisi',       EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'barkod-etiket')),
    (30, '20261105_01_Yuk_Turu',                    EXISTS (SELECT 1 FROM kolon WHERE tablo = 'Sandiklar' AND ad = 'YukTuruId')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'LookupYukTurleri' AND ad = 'Deger')),
    (31, '20261105_02_Yukleme_Planlama',            EXISTS (SELECT 1 FROM kolon WHERE tablo = 'YuklemePlanYukleri' AND ad = 'ElleDegisenIzinler')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'EkipmanKonfigurasyonRevizyonlari' AND ad = 'TeknikVeriJson')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'yukleme-planlama')),
    (32, '20261105_03_Yukleme_Yerlesim',            EXISTS (SELECT 1 FROM kolon WHERE tablo = 'YuklemePlanRevizyonlari' AND ad = 'YerlesimJson')),
    (33, '20261109_01_Arac_Yukleme',                EXISTS (SELECT 1 FROM kolon WHERE tablo = 'YuklemeOturumlari' AND ad = 'RevizyonNo')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'YuklemeOturumYukleri' AND ad = 'YukAnahtari')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'arac-yukleme')),
    (34, '20261112_01_Saha_Iptal_Proje_Sevk_Durumu', NOT EXISTS (SELECT 1 FROM saha_iptal_onarilacak)),
    (35, '20261117_01_Saha_Kapanis_Proje_Sevk_Durumu', NOT EXISTS (SELECT 1 FROM saha_kapanis_onarilacak)),
    (36, '20261119_01_Geri_Gonderim_Sevk_Partisi_Sayaci', NOT EXISTS (SELECT 1 FROM geri_gonderim_onarilacak)),
    (37, '20261119_02_Yukleme_Arac_Aileleri',       EXISTS (SELECT 1 FROM kolon WHERE tablo = 'EkipmanTipleri' AND ad = 'OtomatikSecimSirasi')),
    (38, '20261123_01_Ic_Sandik_Tipi_Aktif',        EXISTS (SELECT 1 FROM kolon WHERE tablo = 'AmbalajIcSandikSablonlari' AND ad = 'Aktif')),
    (39, '20261126_01_Finans_OzelIs_Agirlik',       EXISTS (SELECT 1 FROM kolon WHERE tablo = 'FinansIsKayitlari' AND ad = 'GrossKg')),
    (40, '20261127_01_Arac_Sofor_Tanimlari',        EXISTS (SELECT 1 FROM kolon WHERE tablo = 'Araclar' AND ad = 'Plaka')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'Soforler' AND ad = 'TcKimlikNoSifreli')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'arac-sofor-tanimlari')),
    (41, '20261127_02_Grid_Seferleri',              EXISTS (SELECT 1 FROM kolon WHERE tablo = 'GridSeferleri' AND ad = 'SeferNo')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'GridSevkKayitlari' AND ad = 'PartiNo')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-seferleri')),
    (42, '20261128_01_Grid_Irsaliye',               EXISTS (SELECT 1 FROM kolon WHERE tablo = 'GridSeferleri' AND ad = 'IrsaliyeNo')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'GridSevkKayitlari' AND ad = 'IrsaliyeSonrasiEklendi')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-sefer-irsaliye')),
    (43, '20261128_02_Sandik_Kalite_Onayi',         EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SandikKaliteOnaylari' AND ad = 'KaldirmaTuruId')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'sandik-kalite-onayi')),
    (44, '20261203_01_Grid_Irsaliye_Sahadan',       EXISTS (SELECT 1 FROM kolon WHERE tablo = 'GridSeferleri' AND ad = 'IslemAnahtari')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'GridSevkKayitlari' AND ad = 'EklendigiRevizyonNo')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'GridIrsaliyeEkleri' AND ad = 'IslemAnahtari')),
    (45, '20261204_01_Grid_Sandik_Kapat_Yetkisi',   EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-sandik-kapat')),
    (46, '20261204_02_Sandik_Malzeme_Kullanimi',    EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SandikMalzemeKullanimlari' AND ad = 'MalzemeAdi')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'sandik-malzeme-kullanimi')),
    (47, '20261204_03_UcK_Saha_Gorunumu_Yetkisi',   EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'uck-saha-gorunumu')),
    (48, '20261205_01_Proje_Mudurleri',             EXISTS (SELECT 1 FROM kolon WHERE tablo = 'ProjeMuduruYazilislari' AND ad = 'AdAnahtari')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'Projeler' AND ad = 'ProjeMuduruKullaniciId')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'proje-tum-projeler')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'proje-mudurleri')),
    (49, '20261206_01_Sandik_Kalite_Kontrol_Maddeleri', EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SandikKaliteKontrolMaddeleri' AND ad = 'MaddeTanimId')
                                                    AND EXISTS (SELECT 1 FROM kolon WHERE tablo = 'KaliteKontrolMaddeTanimlari' AND ad = 'AktifMi')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'sandik-kalite-maddeleri')),
    (50, '20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip', EXISTS (SELECT 1 FROM kolon WHERE tablo = 'SandikKaliteKontrolMaddeleri' AND ad = 'Sonuc')
                                                    AND EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'gunluk-sandik-takibi')),
    (51, '20261208_01_Ambalaj_Sekme_Yetkisine_Gecis', EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'ambalaj-sekme-uretim')
                                                    AND NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'ambalaj-kayit-duzenle')),
    (52, '20261208_02_Grid_Sandik_Kalite_Onayi_Yetkisi', EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-sandik-kalite-onayi')),
    (53, '20261210_01_Finans_M3_Fiyat_Basamagi',    EXISTS (SELECT 1 FROM kolon WHERE tablo = 'FinansIsKayitlari' AND ad = 'M3FiyatBasamagi')),
    (54, '20261211_01_Finans_Satir_Yuvarlama_Farki', EXISTS (SELECT 1 FROM kolon WHERE tablo = 'FinansIsKayitlari' AND ad = 'SatirYuvarlamaFarki')),
    (55, '20261211_02_Onay_Gecmisi_Tumu_Yetkisi',   EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'onay-gecmisi-tumu'))
) AS t(sira, betik, uygulandi)
LEFT JOIN kayit k ON k.ad = t.betik
ORDER BY t.sira;
