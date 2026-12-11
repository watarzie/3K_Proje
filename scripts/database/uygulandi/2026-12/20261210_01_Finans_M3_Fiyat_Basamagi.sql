-- =====================================================================================
-- 53 · Finans m³ tutarı görünen 3 basamaklı m³ ile (10 Aralık 2026, canlı PA600-27)
--
-- Sorun: m³ ile fiyatlanan iş kaydının neti saklanan 6 basamaklı m³ ile hesaplanıyordu (11,081200 × 561 = 6.216,55),
-- ekranlar m³'ü 3 basamak gösteriyor ve kullanıcı 11,081 × 561 = 6.216,44 bekliyor.
--
-- Karar: saklanan m³ 6 basamak kalır (Ambalaj = Finans). Yalnız tutar çarpımında, sandık (iş kaydı) başına, m³ kaydın
-- basamağına yarımlar sıfırdan uzağa yuvarlanır: net = round(fiyat × round(m³, basamak), 2). Malzemeli (kontrplak)
-- kayıtta kontra ve ahşap m³ ayrı ayrı yuvarlanır.
--
-- FinansIsKayitlari."M3FiyatBasamagi" (smallint NOT NULL, yalnız 3 ya da 6, CK_FinansIsKayitlari_M3FiyatBasamagi):
--   3 = yeni kural (görünen 3 basamaklı m³). Aktif (iptal edilmemiş) PO kalemi olmayan bütün kayıtlar ve bundan sonraki
--       her yeni kayıt (kolon varsayılanı ve uygulama varsayılanı 3).
--   6 = eski kural (saklanan m³'ün tamamı). Aktif PO kalemi olan kayıtlar: neti PO'da sabitlendi; kuruş farkı yüzünden
--       "Kısmi Sipariş"e düşmesinler diye eski kuralda kalır.
-- Basamak kayıt güncellenirken değişmez; PO'su sonradan iptal edilen eski kayıt 6'da kalır.
--
-- Veri değişikliği yalnız kolonun eklendiği ilk çalıştırmada yapılır: kolon varsa hiçbir kayıt güncellenmez (yeni
-- kuralla PO açılmış kayıtlar 6'ya çevrilmez). Kolon kaybı yoktur, saklanan m³ ve tutar kolonları değişmez; neti
-- değişen PO'suz kayıtların tutarı hesaplanan bir değerdir (saklanmaz). Yeni API'den ÖNCE uygulanır (yeni API kolonu
-- okur ve yazar); eski API çalışırken uygulanabilir (eski API kolonu okumaz, yeni kayıt varsayılan 3 alır ama eski API
-- onu tam m³ ile hesaplar — ikisi aynı dağıtımda alınır). Yalnız Finans tablosuna kolon ekler; Ambalaj'a dokunmaz.
--
-- ÖNİZLEME (salt okunur, betikten ÖNCE ayrı çalıştırın; hiçbir şey değiştirmez). Para birimi başına: eski kuralda
-- kalacak (aktif PO'lu) kayıt, yeni kurala geçecek kayıt, PO'suz olup neti değişecek m³ kaydı, toplam net farkı
-- (yeni − eski) ve PO öncesi onayı düşecek kayıt (onaylı net tutar yeni netle tutmayan).
/*
WITH aktif_po AS (
    SELECT DISTINCT k."FinansIsKaydiId" AS id
    FROM "FinansSiparisKalemleri" k JOIN "FinansSiparisleri" s ON s."Id" = k."FinansSiparisId"
    WHERE NOT s."IptalEdildi"),
net AS (
    SELECT i."ParaBirimiSnapshot" AS para_birimi, a.id IS NOT NULL AS po_var, i."PoOnayNetTutar" AS onay_net,
           CASE WHEN i."ManuelNetTutar" IS NOT NULL THEN i."ManuelNetTutar"
                WHEN i."AhsapBirimFiyatSnapshot" IS NOT NULL THEN round(i."BirimFiyatSnapshot" * COALESCE(i."KontraM3", i."ToplamM3" - COALESCE(i."AhsapM3", 0))
                                                                      + i."AhsapBirimFiyatSnapshot" * COALESCE(i."AhsapM3", 0), 2)
                WHEN i."FiyatlandirmaBirimiSnapshot" = 2 THEN round(i."BirimFiyatSnapshot" * i."ToplamM3", 2) END AS eski,
           CASE WHEN i."ManuelNetTutar" IS NOT NULL THEN i."ManuelNetTutar"
                WHEN i."AhsapBirimFiyatSnapshot" IS NOT NULL THEN round(i."BirimFiyatSnapshot" * round(COALESCE(i."KontraM3", i."ToplamM3" - COALESCE(i."AhsapM3", 0)), 3)
                                                                      + i."AhsapBirimFiyatSnapshot" * round(COALESCE(i."AhsapM3", 0), 3), 2)
                WHEN i."FiyatlandirmaBirimiSnapshot" = 2 THEN round(i."BirimFiyatSnapshot" * round(i."ToplamM3", 3), 2) END AS yeni
    FROM "FinansIsKayitlari" i LEFT JOIN aktif_po a ON a.id = i."Id")
SELECT para_birimi,
       count(*) FILTER (WHERE po_var)                                     AS eski_kuralda_kalacak,
       count(*) FILTER (WHERE NOT po_var)                                 AS yeni_kurala_gececek,
       count(*) FILTER (WHERE NOT po_var AND yeni <> eski)                AS neti_degisecek,
       COALESCE(sum(yeni - eski) FILTER (WHERE NOT po_var), 0)            AS toplam_net_farki,
       count(*) FILTER (WHERE NOT po_var AND onay_net IS NOT NULL AND onay_net <> yeni AND yeni <> eski) AS po_onayi_dusecek
FROM net
GROUP BY para_birimi
ORDER BY para_birimi;
*/
-- =====================================================================================
BEGIN;

-- Kolon eklemesi tabloyu COMMIT'e kadar kilitler; uzun süren bir Finans sorgusu varsa beklemeden durur, tekrar çalıştırılır.
SET LOCAL lock_timeout = '5s';

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'public' AND table_name = 'FinansIsKayitlari' AND column_name = 'M3FiyatBasamagi') THEN
        -- Var olan bütün kayıtlar önce eski kuralla (6) gelir; aynı blokta aktif PO kalemi olmayanlar yeni kurala geçer.
        ALTER TABLE "FinansIsKayitlari" ADD COLUMN "M3FiyatBasamagi" smallint NOT NULL DEFAULT 6;
        UPDATE "FinansIsKayitlari" i SET "M3FiyatBasamagi" = 3
        WHERE NOT EXISTS (SELECT 1 FROM "FinansSiparisKalemleri" k
                          JOIN "FinansSiparisleri" s ON s."Id" = k."FinansSiparisId"
                          WHERE k."FinansIsKaydiId" = i."Id" AND NOT s."IptalEdildi");
        RAISE NOTICE 'M3FiyatBasamagi: % kayıt eski kuralda (6), % kayıt yeni kuralda (3).',
            (SELECT count(*) FROM "FinansIsKayitlari" WHERE "M3FiyatBasamagi" = 6),
            (SELECT count(*) FROM "FinansIsKayitlari" WHERE "M3FiyatBasamagi" = 3);
    END IF;
END $$;

-- Bundan sonraki her yeni kayıt yeni kuralla; tekrar çalıştırmada aynı değer yazılır.
ALTER TABLE "FinansIsKayitlari" ALTER COLUMN "M3FiyatBasamagi" SET DEFAULT 3;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conrelid = '"FinansIsKayitlari"'::regclass AND conname = 'CK_FinansIsKayitlari_M3FiyatBasamagi') THEN
        ALTER TABLE "FinansIsKayitlari" ADD CONSTRAINT "CK_FinansIsKayitlari_M3FiyatBasamagi" CHECK ("M3FiyatBasamagi" IN (3, 6));
    END IF;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261210_01_Finans_M3_Fiyat_Basamagi', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
