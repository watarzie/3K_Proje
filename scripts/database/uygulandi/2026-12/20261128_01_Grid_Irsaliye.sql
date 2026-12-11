-- =====================================================================================
-- 42 · Grid Nakliye, Faz 3 (28 Kasım 2026): Grid sefer irsaliyesi, irsaliyeye sonradan ek ve irsaliye izni.
--
-- 1) GridSeferleri: "IrsaliyeNo" (varchar(20), boş olabilir; "IRS-{yıl}-{sıra:D6}", seferin yola çıktığı anda verilir;
--    benzersiz kısmi indeks IX_GridSeferleri_IrsaliyeNo, boşlar hariç), "IrsaliyeTarihi" (yola çıkış anı) ve
--    "IrsaliyeRevizyonNo" (integer, NOT NULL, varsayılan 0, >= 0; kesilmiş irsaliyeye sonradan kalem eklendikçe bir artar).
--    Kısıt CK_GridSeferleri_Irsaliye: numara ve tarih birlikte dolar; numara yalnız Yolda (2) seferde vardır ve Yolda
--    seferde her zaman vardır.
-- 2) GridSevkKayitlari: "IrsaliyeSonrasiEklendi" (boolean, NOT NULL, varsayılan false), "SefereEklenmeTarihi" ve
--    "SefereEkleyenKullaniciId" (yalnız iz; Kullanicilar'a FK yok) ve "GeriAlinmaTarihi" (kaydın Geri Alındı'ya geçtiği an;
--    irsaliyenin "kesildikten sonra geri alınan kalemler" bölümü bunu kesimle karşılaştırır; var olan Geri Alındı kayıtta son
--    yazım anıyla bir kez doldurulur). Kısıt CK_GridSevkKayitlari_IrsaliyeSonrasi: sonradan
--    eklenen kayıt bir sefere bağlıdır ve eklenme anını taşır. Var olan kayıtlar "sonradan eklenmedi" (false) başlar.
-- 3) Geri doldurma: numarası boş Yolda seferlere çıkış tarihi sırasıyla (aynı anda kimlik sırasıyla) numara verilir;
--    yıl çıkış yılıdır, sıra o yılın en büyük numarasından devam eder (uygulamadaki GridIrsaliyeKurali ile aynı biçim).
--    İrsaliye tarihi çıkış tarihidir (çıkış tarihi boşsa oluşturma tarihi). Revizyon 0 kalır. Faz 2 (41) canlıya
--    alınmadığı için canlıda yola çıkmış sefer yoktur; geri doldurma yerel ve test veritabanları içindir.
-- 4) İzin: grid-sefer-irsaliye (5272, Route yok, grid-seferleri 5271'in altında, MENU.GRID_SEFER_IRSALIYE,
--    ri-file-text-line): R irsaliye PDF'ini indirir (şoförün tam TC kimlik numarasını içerir). Yalnız Admin W; diğer
--    roller rol yönetiminden eklenir. Üst düğüm tavandır (ayrıca grid-seferleri R gerekir).
--
-- Yıkıcı değildir, tekrar çalıştırılabilir: kolon/kısıt/indeks/düğüm varsa eklenmez, dolu irsaliye numarası ve verilmiş
-- izin değiştirilmez. 41 uygulanmamışsa (GridSeferleri, GridSevkKayitlari ya da grid-seferleri düğümü yoksa) veya 5272 /
-- grid-sefer-irsaliye başka kayda aitse hiçbir şey değiştirmeden durur. Kolon ve kısıt eklemek GridSeferleri ve
-- GridSevkKayitlari'ni kısa süre kilitler (kilit 5 sn içinde alınamazsa betik durur, tekrar çalıştırılır); Grid/3K iş
-- tablolarına (CekiSatirlari, Projeler…) dokunmaz. Yeni API'den önce uygulanır (yeni API kolonları okur ve yazar;
-- yoksa sefer ekranları ve sevk kayıtlarının uzlaştırması hata verir, Grid/3K kaydetmeleri bozulmaz). Finans/Ambalaj
-- tablosuna dokunmaz.
-- =====================================================================================
BEGIN;
-- Kolon ve kısıt eklemek sefer ve kayıt tablolarını kısa süre kilitler; yoğun yazmada uzun beklemek yerine durur.
SET LOCAL lock_timeout = '5s';

DO $$
BEGIN
    IF to_regclass('"GridSeferleri"') IS NULL OR to_regclass('"GridSevkKayitlari"') IS NULL
       OR NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Id" = 5271 AND "Kod" = 'grid-seferleri') THEN
        RAISE EXCEPTION '41 numaralı betik (20261127_02_Grid_Seferleri) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu.';
    END IF;
    IF EXISTS (SELECT 1 FROM "MenuTanimlari"
               WHERE ("Id" = 5272 AND "Kod" <> 'grid-sefer-irsaliye') OR ("Kod" = 'grid-sefer-irsaliye' AND "Id" <> 5272)) THEN
        RAISE EXCEPTION '5272 numaralı menü tanımı veya grid-sefer-irsaliye kodu başka bir kayda ait; betik durduruldu.';
    END IF;
END $$;

-- ===== Kolonlar =====
ALTER TABLE "GridSeferleri" ADD COLUMN IF NOT EXISTS "IrsaliyeNo" character varying(20);
ALTER TABLE "GridSeferleri" ADD COLUMN IF NOT EXISTS "IrsaliyeTarihi" timestamp without time zone;
ALTER TABLE "GridSeferleri" ADD COLUMN IF NOT EXISTS "IrsaliyeRevizyonNo" integer NOT NULL DEFAULT 0;
ALTER TABLE "GridSevkKayitlari" ADD COLUMN IF NOT EXISTS "IrsaliyeSonrasiEklendi" boolean NOT NULL DEFAULT FALSE;
ALTER TABLE "GridSevkKayitlari" ADD COLUMN IF NOT EXISTS "SefereEklenmeTarihi" timestamp without time zone;
ALTER TABLE "GridSevkKayitlari" ADD COLUMN IF NOT EXISTS "SefereEkleyenKullaniciId" integer;
ALTER TABLE "GridSevkKayitlari" ADD COLUMN IF NOT EXISTS "GeriAlinmaTarihi" timestamp without time zone;
-- Var olan Geri Alındı kayıtların geri alma anı bilinmez; son yazım anıyla doldurulur (yalnız boşsa; tekrar değiştirmez).
UPDATE "GridSevkKayitlari" SET "GeriAlinmaTarihi" = COALESCE("UpdatedDate", "CreatedDate")
WHERE "Durum" = 5 AND "GeriAlinmaTarihi" IS NULL;

-- ===== Geri doldurma: numarası boş Yolda seferler (çıkış tarihi sırasıyla) =====
WITH bekleyen AS (
    SELECT s."Id",
           COALESCE(s."CikisTarihi", s."CreatedDate") AS tarih,
           EXTRACT(YEAR FROM COALESCE(s."CikisTarihi", s."CreatedDate"))::integer AS yil,
           row_number() OVER (PARTITION BY EXTRACT(YEAR FROM COALESCE(s."CikisTarihi", s."CreatedDate"))
                              ORDER BY COALESCE(s."CikisTarihi", s."CreatedDate"), s."Id") AS sira
    FROM "GridSeferleri" s
    WHERE s."Durum" = 2 AND s."IrsaliyeNo" IS NULL
),
yil_sonu AS (
    SELECT substring(n."IrsaliyeNo" FROM 5 FOR 4)::integer AS yil, max(substring(n."IrsaliyeNo" FROM 10)::integer) AS son
    FROM "GridSeferleri" n
    WHERE n."IrsaliyeNo" ~ '^IRS-[0-9]{4}-[0-9]+$'
    GROUP BY 1
)
UPDATE "GridSeferleri" s
SET "IrsaliyeNo" = 'IRS-' || b.yil || '-' || lpad((COALESCE(y.son, 0) + b.sira)::text, 6, '0'),
    "IrsaliyeTarihi" = b.tarih
FROM bekleyen b
LEFT JOIN yil_sonu y ON y.yil = b.yil
WHERE s."Id" = b."Id";

-- ===== Kısıtlar ve indeks =====
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_GridSeferleri_Irsaliye') THEN
        ALTER TABLE "GridSeferleri" ADD CONSTRAINT "CK_GridSeferleri_Irsaliye"
            CHECK (("IrsaliyeNo" IS NULL) = ("IrsaliyeTarihi" IS NULL) AND ("IrsaliyeNo" IS NOT NULL) = ("Durum" = 2));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_GridSeferleri_IrsaliyeRevizyonNo') THEN
        ALTER TABLE "GridSeferleri" ADD CONSTRAINT "CK_GridSeferleri_IrsaliyeRevizyonNo" CHECK ("IrsaliyeRevizyonNo" >= 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_GridSevkKayitlari_IrsaliyeSonrasi') THEN
        ALTER TABLE "GridSevkKayitlari" ADD CONSTRAINT "CK_GridSevkKayitlari_IrsaliyeSonrasi"
            CHECK (NOT "IrsaliyeSonrasiEklendi" OR ("GridSeferiId" IS NOT NULL AND "SefereEklenmeTarihi" IS NOT NULL));
    END IF;
END $$;
-- Aynı anda yola çıkan iki sefer aynı numarayı alamaz (ikincisi 409); yola çıkmamış seferde numara boştur.
CREATE UNIQUE INDEX IF NOT EXISTS "IX_GridSeferleri_IrsaliyeNo" ON "GridSeferleri" ("IrsaliyeNo") WHERE "IrsaliyeNo" IS NOT NULL;

-- ===== İzin =====
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-sefer-irsaliye') THEN
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (5272, 'grid-sefer-irsaliye', 'MENU.GRID_SEFER_IRSALIYE', 'ri-file-text-line', NULL,
                (SELECT COALESCE(max("Sira"), 0) + 1 FROM "MenuTanimlari" WHERE "ParentId" = 5271), 5271,
                now() AT TIME ZONE 'Europe/Istanbul', '20261128_01_Grid_Irsaliye.sql');
    END IF;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
END $$;

-- Yalnız Admin W; diğer roller rol yönetiminden eklenir. Verilmiş izin değiştirilmez.
INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
SELECT 1, m."Id", (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
       now() AT TIME ZONE 'Europe/Istanbul', '20261128_01_Grid_Irsaliye.sql'
FROM "MenuTanimlari" m
WHERE m."Kod" = 'grid-sefer-irsaliye'
  AND EXISTS (SELECT 1 FROM "Roller" WHERE "Id" = 1)
  AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" mevcut WHERE mevcut."RolId" = 1 AND mevcut."MenuTanimiId" = m."Id");

DO $$
DECLARE
    satir record;
BEGIN
    FOR satir IN
        SELECT r."Ad" AS rol, m."Kod" AS kod, tip."Deger" AS seviye
        FROM "RolYetkileri" ry
        JOIN "Roller" r ON r."Id" = ry."RolId"
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId"
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        WHERE m."Kod" IN ('grid-seferleri', 'grid-sefer-irsaliye')
        ORDER BY r."Id", m."Id"
    LOOP
        RAISE NOTICE 'Rol "%": % = %', satir.rol, satir.kod, satir.seviye;
    END LOOP;
    RAISE NOTICE 'Numarası boş Yolda sefer kalmadı: %',
        NOT EXISTS (SELECT 1 FROM "GridSeferleri" WHERE "Durum" = 2 AND "IrsaliyeNo" IS NULL);
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261128_01_Grid_Irsaliye', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
