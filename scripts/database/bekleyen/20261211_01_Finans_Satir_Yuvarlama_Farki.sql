-- =====================================================================================
-- 54 · Finans aylık satır yuvarlaması (11 Aralık 2026, canlı PA600-27; 53'ün üzerine, 53 geri alınmaz)
--
-- Sorun: 53'ten sonra her sandığın neti görünen 3 basamaklı sandık m³'üyle hesaplanıyor; aylık özet satırı ise sandık
-- m³'lerinin toplamını gösteriyor. PA600-27 SARF: satır 1,219 m³ × 500 = 609,50 beklenirken sandık netlerinin toplamı
-- 609,00 (NET: 11,081 × 561 = 6.216,44 beklenirken 6.216,43).
--
-- Karar: aylık satırın neti = round(fiyat × round(Σ m³, 3), 2); malzemeli (kontrplak) satırda
-- round(kontra fiyatı × round(Σ kontra m³, 3) + ahşap fiyatı × round(Σ ahşap m³, 3), 2). Satırla sandık netlerinin
-- toplamı arasındaki kuruş farkı satırın SERBEST kayıtlarına dağıtılır ve kayıtta saklanır:
--   FinansIsKayitlari."SatirYuvarlamaFarki" numeric(18,2) NOT NULL DEFAULT 0;
--   iş neti = COALESCE("ManuelNetTutar", taban net + "SatirYuvarlamaFarki").
-- Satır: aylık özetin satırı (proje ya da elle proje no + müşteri, iş türü, özel sandıkta sandık tipi, ölçülü türde ölçü,
-- iç sandıkta şablon, ürün, fiyatlandırma birimi, birim fiyat, ahşap fiyatı, para birimi, KDV, finans dönemi ayı); Özel
-- İş kaydı kendi satırıdır. Satırdaki kayıtlar: Özel İş her durumda, diğerleri kaynağı aktif ve iptal edilmemişse.
-- Donuk kayıt değişmez; neti hedeften düşülür. Donuk: aktif PO kalemi, elle girilmiş net, PO öncesi onaylanmış net
-- ("PoOnayNetTutar" dolu) ya da son Onay Merkezi kaydı karar/yürütme bekleyen PO onay talebi (reddedilen talep donuk
-- değildir). Fark D = hedef − Σ donuk net − Σ serbest taban; |D| güvenlik sınırını (kayıt sayısı × (birim fiyat [+ ahşap
-- fiyatı] × 0,0005 + 0,005) + 0,01) aşarsa fark yuvarlamadan gelmiyordur ve satıra dokunulmaz. Kuruşlar yalnız UYGUN
-- (serbest, m³'ü ve tabanı sıfırdan büyük) kayıtlara verilir: fark pozitifse kesin tutarı (m³ yuvarlanmadan) tabana göre
-- en çok aşağı yuvarlanmış kayıttan, negatifse en çok yukarı yuvarlanmıştan başlayarak, eşitlikte Id sırasıyla birer
-- birer; kuruş sayısı kayıt sayısını aşarsa tur atılır. Negatif farkta bir kayda tabanından fazlası düşülmez (net eksiye
-- inmez); uygun kayıt kalmazsa kalan dağıtılmaz.
-- Bu, C# kuralının (3K.Core/Models/FinansSatirYuvarlamasi.cs) birebir SQL karşılığıdır; eşliği
-- CanliyaAlimBetikleriTests sınar. Bundan sonra satırı etkileyen her Finans yazması farkı uygulamada yeniden yazar.
--
-- Veri değişikliği yalnız kolonun eklendiği ilk çalıştırmada yapılır: kolon varsa hiçbir kayıt güncellenmez. Yalnız
-- m³ satırlarındaki serbest kayıtların farkı yazılır; PO'lu, PO öncesi onaylı ya da onay bekleyen kayıt, PO kalemi ve
-- fatura değişmez, verilmiş PO öncesi onay düşmez. Kolon kaybı yoktur. Yeni API'den ÖNCE uygulanır (yeni API kolonu okur
-- ve yazar). Eski API çalışırken uygulanırsa eski API farkı görmez ve yeniden yazmaz; betik ile yeni API aynı dağıtımda
-- alınmalıdır.
--
-- ÖNİZLEME (salt okunur, betikten ÖNCE ayrı çalıştırın; hiçbir şey değiştirmez; kolon henüz yokken fark 0 sayılır).
-- Para birimi başına: m³ satırı sayısı, dağıtım yapılacak satır, uygun kaydı olmadığı için düzeltilemeyen satır (farkı
-- var, serbest m³'lü kaydı yok), güvenlik sınırını aştığı için dokunulmayacak satır, farkı değişecek kayıt ve en büyük
-- sandık farkı (mutlak). Sınırı aşan satır varsa betikten önce incelenmelidir (ör. elle girilmiş net).
/*
WITH aktif_po AS (
    SELECT DISTINCT k."FinansIsKaydiId" AS id
    FROM "FinansSiparisKalemleri" k JOIN "FinansSiparisleri" s ON s."Id" = k."FinansSiparisId"
    WHERE NOT s."IptalEdildi"),
-- Talebin son Onay Merkezi kaydı hâlâ karar ya da yürütme bekliyor (C#: FinansPoOnayKurali.KararBekliyor).
onay_bekleyen AS (
    SELECT DISTINCT ON (o."ReferansId") o."ReferansId" AS talep_id,
           o."Durum" = 1 OR (o."Durum" = 2 AND o."CalistirmaDurumu" NOT IN (3, 4, 5)) AS bekliyor
    FROM "OnayBekleyenIslemler" o
    WHERE o."ReferansTipi" = 'FinansPoOnayTalebi' AND o."ReferansId" IS NOT NULL
    ORDER BY o."ReferansId", o."Id" DESC),
kayit AS (
    SELECT i."Id", i."ParaBirimiSnapshot" AS para_birimi,
           i."ManuelNetTutar" IS NOT NULL OR i."PoOnayNetTutar" IS NOT NULL OR a.id IS NOT NULL
             OR (i."PoOnayTalebiId" IS NOT NULL AND COALESCE(ob.bekliyor, false)) AS donuk,
           i."FiyatlandirmaBirimiSnapshot" = 2 OR i."AhsapBirimFiyatSnapshot" IS NOT NULL AS m3_satiri,
           i."BirimFiyatSnapshot" AS bf, i."AhsapBirimFiyatSnapshot" AS abf, i."ToplamM3" AS toplam,
           COALESCE(i."KontraM3", i."ToplamM3" - COALESCE(i."AhsapM3", 0)) AS kontra, COALESCE(i."AhsapM3", 0) AS ahsap,
           i."ManuelNetTutar" AS manuel,
           CASE WHEN i."AhsapBirimFiyatSnapshot" IS NOT NULL
                THEN round(i."BirimFiyatSnapshot" * round(COALESCE(i."KontraM3", i."ToplamM3" - COALESCE(i."AhsapM3", 0)), i."M3FiyatBasamagi")
                           + i."AhsapBirimFiyatSnapshot" * round(COALESCE(i."AhsapM3", 0), i."M3FiyatBasamagi"), 2)
                ELSE round(i."BirimFiyatSnapshot" * CASE i."FiyatlandirmaBirimiSnapshot" WHEN 1 THEN i."Adet"
                                                          WHEN 2 THEN round(i."ToplamM3", i."M3FiyatBasamagi") ELSE 1 END, 2) END AS taban,
           dense_rank() OVER (ORDER BY
               CASE WHEN i."IsTuru" = 8 THEN i."Id" END, i."ProjeId",
               CASE WHEN i."ProjeId" IS NULL THEN i."ProjeNo" END, CASE WHEN i."ProjeId" IS NULL THEN i."Musteri" END,
               i."IsTuru", CASE WHEN i."IsTuru" IN (2, 3, 4, 5) THEN i."SandikTipi" END,
               CASE WHEN i."IsTuru" IN (2, 3, 4, 5, 8) THEN i."Boy" END, CASE WHEN i."IsTuru" IN (2, 3, 4, 5, 8) THEN i."En" END,
               CASE WHEN i."IsTuru" IN (2, 3, 4, 5, 8) THEN i."Yukseklik" END, CASE WHEN i."IsTuru" = 3 THEN i."IcSandikSablonId" END,
               i."FinansUrunId", i."FiyatlandirmaBirimiSnapshot", i."BirimFiyatSnapshot", i."AhsapBirimFiyatSnapshot",
               i."ParaBirimiSnapshot", i."KdvOraniSnapshot", date_trunc('month', i."FinansDonemi")) AS satir
    FROM "FinansIsKayitlari" i
    LEFT JOIN aktif_po a ON a.id = i."Id"
    LEFT JOIN onay_bekleyen ob ON ob.talep_id = i."PoOnayTalebiId"
    WHERE i."IsTuru" = 8 OR (i."KaynakAktif" AND NOT i."IptalEdildi")),
satir AS (
    SELECT k.*,
           CASE WHEN abf IS NOT NULL THEN round(bf * round(sum(kontra) OVER w, 3) + abf * round(sum(ahsap) OVER w, 3), 2)
                ELSE round(bf * round(sum(toplam) OVER w, 3), 2) END
             - COALESCE(sum(COALESCE(manuel, taban)) FILTER (WHERE donuk) OVER w, 0)
             - COALESCE(sum(taban) FILTER (WHERE NOT donuk) OVER w, 0) AS d,
           count(*) OVER w AS kayit_sayisi,
           count(*) FILTER (WHERE NOT donuk) OVER w AS serbest_sayisi,
           count(*) FILTER (WHERE NOT donuk AND toplam > 0 AND taban > 0) OVER w AS uygun_sayisi
    FROM kayit k
    WHERE m3_satiri
    WINDOW w AS (PARTITION BY satir)),
-- Güvenlik sınırı (C#: FinansSatirYuvarlamasi.GuvenlikSiniri): |D| ≤ kayıt sayısı × (fiyat × 0,0005 + 0,005) + 0,01.
sinir AS (
    SELECT s.*, abs(s.d) <= s.kayit_sayisi * ((s.bf + COALESCE(s.abf, 0)) * 0.0005 + 0.005) + 0.01 AS sinir_icinde
    FROM satir s),
-- Uygun kayıt: serbest, m³'ü ve tabanı sıfırdan büyük. Negatif farkta kayda tabanından fazlası düşülmez (tavan).
uygun AS (
    SELECT s."Id", s.satir, sign(s.d) AS isaret, round(abs(s.d) * 100)::bigint AS birim,
           CASE WHEN s.d >= 0 THEN round(abs(s.d) * 100)::bigint
                ELSE least(round(s.taban * 100)::bigint, round(abs(s.d) * 100)::bigint) END AS tavan,
           row_number() OVER (PARTITION BY s.satir
                              ORDER BY CASE WHEN s.d >= 0 THEN (CASE WHEN s.abf IS NOT NULL THEN s.bf * s.kontra + s.abf * s.ahsap ELSE s.bf * s.toplam END) - s.taban END DESC,
                                       CASE WHEN s.d < 0 THEN (CASE WHEN s.abf IS NOT NULL THEN s.bf * s.kontra + s.abf * s.ahsap ELSE s.bf * s.toplam END) - s.taban END,
                                       s."Id") AS sira
    FROM sinir s
    WHERE NOT s.donuk AND s.sinir_icinde AND s.toplam > 0 AND s.taban > 0 AND s.d <> 0),
-- Tur atma: (tur, sıra) çiftleri tur ≤ tavan iken sıralanır, satırın ilk "birim" çifti birer kuruştur.
pay AS (
    SELECT u."Id", u.isaret, u.birim, row_number() OVER (PARTITION BY u.satir ORDER BY t.tur, u.sira) AS no
    FROM uygun u CROSS JOIN LATERAL generate_series(1::bigint, u.tavan) AS t(tur)),
fark AS (
    SELECT p."Id", p.isaret * 0.01 * count(*) AS yeni_fark
    FROM pay p
    WHERE p.no <= p.birim
    GROUP BY p."Id", p.isaret)
SELECT s.para_birimi,
       count(DISTINCT s.satir)                                                                    AS m3_satiri,
       count(DISTINCT s.satir) FILTER (WHERE s.d <> 0 AND s.uygun_sayisi > 0 AND s.sinir_icinde)     AS dagitim_gereken_satir,
       count(DISTINCT s.satir) FILTER (WHERE s.d <> 0 AND s.uygun_sayisi = 0)                       AS uygun_kaydi_olmayan_satir,
       count(DISTINCT s.satir) FILTER (WHERE s.d <> 0 AND s.uygun_sayisi > 0 AND NOT s.sinir_icinde) AS siniri_asan_satir,
       count(f."Id") FILTER (WHERE f.yeni_fark <> 0)                                              AS farki_degisecek_kayit,
       COALESCE(max(abs(f.yeni_fark)), 0)                                                         AS en_buyuk_sandik_farki
FROM sinir s LEFT JOIN fark f ON f."Id" = s."Id"
GROUP BY s.para_birimi
ORDER BY s.para_birimi;
*/
-- =====================================================================================
BEGIN;

-- Kolon eklemesi tabloyu COMMIT'e kadar kilitler; uzun süren bir Finans sorgusu varsa beklemeden durur, tekrar çalıştırılır.
SET LOCAL lock_timeout = '5s';

DO $$
DECLARE
    yazilan integer;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'public' AND table_name = 'FinansIsKayitlari' AND column_name = 'SatirYuvarlamaFarki') THEN
        ALTER TABLE "FinansIsKayitlari" ADD COLUMN "SatirYuvarlamaFarki" numeric(18,2) NOT NULL DEFAULT 0;

        -- Önizlemeyle aynı dağıtım (kolon yeni eklendi: bütün farklar 0). Yalnız m³ satırlarının serbest kayıtları yazılır.
        WITH aktif_po AS (
            SELECT DISTINCT k."FinansIsKaydiId" AS id
            FROM "FinansSiparisKalemleri" k JOIN "FinansSiparisleri" s ON s."Id" = k."FinansSiparisId"
            WHERE NOT s."IptalEdildi"),
        -- Talebin son Onay Merkezi kaydı hâlâ karar ya da yürütme bekliyor (C#: FinansPoOnayKurali.KararBekliyor).
        onay_bekleyen AS (
            SELECT DISTINCT ON (o."ReferansId") o."ReferansId" AS talep_id,
                   o."Durum" = 1 OR (o."Durum" = 2 AND o."CalistirmaDurumu" NOT IN (3, 4, 5)) AS bekliyor
            FROM "OnayBekleyenIslemler" o
            WHERE o."ReferansTipi" = 'FinansPoOnayTalebi' AND o."ReferansId" IS NOT NULL
            ORDER BY o."ReferansId", o."Id" DESC),
        kayit AS (
            SELECT i."Id", i."ParaBirimiSnapshot" AS para_birimi,
                   i."ManuelNetTutar" IS NOT NULL OR i."PoOnayNetTutar" IS NOT NULL OR a.id IS NOT NULL
                     OR (i."PoOnayTalebiId" IS NOT NULL AND COALESCE(ob.bekliyor, false)) AS donuk,
                   i."FiyatlandirmaBirimiSnapshot" = 2 OR i."AhsapBirimFiyatSnapshot" IS NOT NULL AS m3_satiri,
                   i."BirimFiyatSnapshot" AS bf, i."AhsapBirimFiyatSnapshot" AS abf, i."ToplamM3" AS toplam,
                   COALESCE(i."KontraM3", i."ToplamM3" - COALESCE(i."AhsapM3", 0)) AS kontra, COALESCE(i."AhsapM3", 0) AS ahsap,
                   i."ManuelNetTutar" AS manuel,
                   CASE WHEN i."AhsapBirimFiyatSnapshot" IS NOT NULL
                        THEN round(i."BirimFiyatSnapshot" * round(COALESCE(i."KontraM3", i."ToplamM3" - COALESCE(i."AhsapM3", 0)), i."M3FiyatBasamagi")
                                   + i."AhsapBirimFiyatSnapshot" * round(COALESCE(i."AhsapM3", 0), i."M3FiyatBasamagi"), 2)
                        ELSE round(i."BirimFiyatSnapshot" * CASE i."FiyatlandirmaBirimiSnapshot" WHEN 1 THEN i."Adet"
                                                                  WHEN 2 THEN round(i."ToplamM3", i."M3FiyatBasamagi") ELSE 1 END, 2) END AS taban,
                   dense_rank() OVER (ORDER BY
                       CASE WHEN i."IsTuru" = 8 THEN i."Id" END, i."ProjeId",
                       CASE WHEN i."ProjeId" IS NULL THEN i."ProjeNo" END, CASE WHEN i."ProjeId" IS NULL THEN i."Musteri" END,
                       i."IsTuru", CASE WHEN i."IsTuru" IN (2, 3, 4, 5) THEN i."SandikTipi" END,
                       CASE WHEN i."IsTuru" IN (2, 3, 4, 5, 8) THEN i."Boy" END, CASE WHEN i."IsTuru" IN (2, 3, 4, 5, 8) THEN i."En" END,
                       CASE WHEN i."IsTuru" IN (2, 3, 4, 5, 8) THEN i."Yukseklik" END, CASE WHEN i."IsTuru" = 3 THEN i."IcSandikSablonId" END,
                       i."FinansUrunId", i."FiyatlandirmaBirimiSnapshot", i."BirimFiyatSnapshot", i."AhsapBirimFiyatSnapshot",
                       i."ParaBirimiSnapshot", i."KdvOraniSnapshot", date_trunc('month', i."FinansDonemi")) AS satir
            FROM "FinansIsKayitlari" i
            LEFT JOIN aktif_po a ON a.id = i."Id"
            LEFT JOIN onay_bekleyen ob ON ob.talep_id = i."PoOnayTalebiId"
            WHERE i."IsTuru" = 8 OR (i."KaynakAktif" AND NOT i."IptalEdildi")),
        satir AS (
            SELECT k.*,
                   CASE WHEN abf IS NOT NULL THEN round(bf * round(sum(kontra) OVER w, 3) + abf * round(sum(ahsap) OVER w, 3), 2)
                        ELSE round(bf * round(sum(toplam) OVER w, 3), 2) END
                     - COALESCE(sum(COALESCE(manuel, taban)) FILTER (WHERE donuk) OVER w, 0)
                     - COALESCE(sum(taban) FILTER (WHERE NOT donuk) OVER w, 0) AS d,
                   count(*) OVER w AS kayit_sayisi,
                   count(*) FILTER (WHERE NOT donuk) OVER w AS serbest_sayisi,
                   count(*) FILTER (WHERE NOT donuk AND toplam > 0 AND taban > 0) OVER w AS uygun_sayisi
            FROM kayit k
            WHERE m3_satiri
            WINDOW w AS (PARTITION BY satir)),
        -- Güvenlik sınırı (C#: FinansSatirYuvarlamasi.GuvenlikSiniri): |D| ≤ kayıt sayısı × (fiyat × 0,0005 + 0,005) + 0,01.
        sinir AS (
            SELECT s.*, abs(s.d) <= s.kayit_sayisi * ((s.bf + COALESCE(s.abf, 0)) * 0.0005 + 0.005) + 0.01 AS sinir_icinde
            FROM satir s),
        -- Uygun kayıt: serbest, m³'ü ve tabanı sıfırdan büyük. Negatif farkta kayda tabanından fazlası düşülmez (tavan).
        uygun AS (
            SELECT s."Id", s.satir, sign(s.d) AS isaret, round(abs(s.d) * 100)::bigint AS birim,
                   CASE WHEN s.d >= 0 THEN round(abs(s.d) * 100)::bigint
                        ELSE least(round(s.taban * 100)::bigint, round(abs(s.d) * 100)::bigint) END AS tavan,
                   row_number() OVER (PARTITION BY s.satir
                                      ORDER BY CASE WHEN s.d >= 0 THEN (CASE WHEN s.abf IS NOT NULL THEN s.bf * s.kontra + s.abf * s.ahsap ELSE s.bf * s.toplam END) - s.taban END DESC,
                                               CASE WHEN s.d < 0 THEN (CASE WHEN s.abf IS NOT NULL THEN s.bf * s.kontra + s.abf * s.ahsap ELSE s.bf * s.toplam END) - s.taban END,
                                               s."Id") AS sira
            FROM sinir s
            WHERE NOT s.donuk AND s.sinir_icinde AND s.toplam > 0 AND s.taban > 0 AND s.d <> 0),
        -- Tur atma: (tur, sıra) çiftleri tur ≤ tavan iken sıralanır, satırın ilk "birim" çifti birer kuruştur.
        pay AS (
            SELECT u."Id", u.isaret, u.birim, row_number() OVER (PARTITION BY u.satir ORDER BY t.tur, u.sira) AS no
            FROM uygun u CROSS JOIN LATERAL generate_series(1::bigint, u.tavan) AS t(tur)),
        fark AS (
            SELECT p."Id", p.isaret * 0.01 * count(*) AS yeni_fark
            FROM pay p
            WHERE p.no <= p.birim
            GROUP BY p."Id", p.isaret)
        UPDATE "FinansIsKayitlari" i SET "SatirYuvarlamaFarki" = f.yeni_fark
        FROM fark f
        WHERE i."Id" = f."Id" AND f.yeni_fark <> 0;
        GET DIAGNOSTICS yazilan = ROW_COUNT;
        RAISE NOTICE 'SatirYuvarlamaFarki: % kayda satır yuvarlama farkı yazıldı.', yazilan;
    END IF;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261211_01_Finans_Satir_Yuvarlama_Farki', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
