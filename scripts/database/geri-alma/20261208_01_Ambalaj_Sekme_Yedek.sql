-- =====================================================================================
-- 51 numaralı betikten (20261208_01_Ambalaj_Sekme_Yetkisine_Gecis.sql) ÖNCE çalıştırılır: betiğin sileceği eski Ambalaj
-- menü tanımlarını ve bunların rol izinlerini yedekler.
--
-- 51, ambalaj-uretim-listesi (46) altındaki eski kodları (işlem, alan maskesi ve durum görünürlüğü kodları; beş yeni
-- sekme düğümü hariç) RolYetkileri kayıtlarıyla birlikte siler. Bu betik o alt ağacın bütün MenuTanimlari satırlarını
-- (derinlikleriyle) "_Yedek_20261208_01_AmbalajMenu" tablosuna, onların RolYetkileri satırlarını
-- "_Yedek_20261208_01_AmbalajRolYetki" tablosuna yazar. Kökün (46) kendi izni 51'de değişmediği için yedeklenmez.
-- Başka hiçbir tabloya dokunmaz.
--
-- Tekrar çalıştırılabilir: tablolar varsa yeniden oluşturulmaz; zaten yedeklenmiş kaydın ilk değeri korunur (51'den sonra
-- tekrar çalıştırılsa da 51 öncesi değer kalır). 51'den sonra İLK kez çalıştırılırsa yedeklenecek eski kod kalmamıştır;
-- betik bunu NOTICE olarak yazar ve geri alma bu yedekle yapılamaz.
-- Geri alma: geri-alma/20261208_01_Ambalaj_Sekme_Geri_Al.sql. Yedek tablolar uygulama tarafından kullanılmaz; doğrulama
-- bittikten sonra kullanıcı elle siler:
--   DROP TABLE "_Yedek_20261208_01_AmbalajRolYetki"; DROP TABLE "_Yedek_20261208_01_AmbalajMenu";
-- =====================================================================================
BEGIN;

CREATE TABLE IF NOT EXISTS "_Yedek_20261208_01_AmbalajMenu" (
    "Id"           integer PRIMARY KEY,
    "Kod"          text NOT NULL,
    "LabelKey"     text NOT NULL,
    "Icon"         text NOT NULL,
    "Route"        text NULL,
    "Sira"         integer NOT NULL,
    "ParentId"     integer NULL,
    "Derinlik"     integer NOT NULL,
    "CreatedDate"  timestamp without time zone NOT NULL,
    "UpdatedDate"  timestamp without time zone NULL,
    "CreatedBy"    text NULL,
    "UpdatedBy"    text NULL,
    "YedekTarihi"  timestamp without time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS "_Yedek_20261208_01_AmbalajRolYetki" (
    "RolId"        integer NOT NULL,
    "MenuTanimiId" integer NOT NULL,
    "YetkiTipiId"  integer NOT NULL,
    "CreatedDate"  timestamp without time zone NOT NULL,
    "UpdatedDate"  timestamp without time zone NULL,
    "CreatedBy"    text NULL,
    "UpdatedBy"    text NULL,
    "YedekTarihi"  timestamp without time zone NOT NULL,
    PRIMARY KEY ("RolId", "MenuTanimiId")
);

-- 51'in sileceği küme: kök ve beş yeni sekme düğümü dışındaki bütün alt ağaç (51'deki "ambalaj_silinecek" ile aynı).
CREATE TEMP TABLE ambalaj_yedeklenecek ON COMMIT DROP AS
WITH RECURSIVE agac AS (
    SELECT m."Id", 0 AS derinlik FROM "MenuTanimlari" m WHERE m."Kod" = 'ambalaj-uretim-listesi'
    UNION ALL
    SELECT c."Id", a.derinlik + 1 FROM "MenuTanimlari" c JOIN agac a ON c."ParentId" = a."Id"
)
SELECT m.*, a.derinlik
FROM agac a
JOIN "MenuTanimlari" m ON m."Id" = a."Id"
WHERE a.derinlik > 0
  AND m."Kod" NOT IN ('ambalaj-sekme-uretim', 'ambalaj-sekme-ozel-sandik', 'ambalaj-sekme-ic-sandik',
                      'ambalaj-sekme-raporlar', 'ambalaj-kritik-islem');

INSERT INTO "_Yedek_20261208_01_AmbalajMenu"
    ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "Derinlik",
     "CreatedDate", "UpdatedDate", "CreatedBy", "UpdatedBy", "YedekTarihi")
SELECT y."Id", y."Kod", y."LabelKey", y."Icon", y."Route", y."Sira", y."ParentId", y.derinlik,
       y."CreatedDate", y."UpdatedDate", y."CreatedBy", y."UpdatedBy", now() AT TIME ZONE 'Europe/Istanbul'
FROM ambalaj_yedeklenecek y
ON CONFLICT ("Id") DO NOTHING;

INSERT INTO "_Yedek_20261208_01_AmbalajRolYetki"
    ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "UpdatedDate", "CreatedBy", "UpdatedBy", "YedekTarihi")
SELECT ry."RolId", ry."MenuTanimiId", ry."YetkiTipiId", ry."CreatedDate", ry."UpdatedDate", ry."CreatedBy", ry."UpdatedBy",
       now() AT TIME ZONE 'Europe/Istanbul'
FROM "RolYetkileri" ry
WHERE ry."MenuTanimiId" IN (SELECT "Id" FROM ambalaj_yedeklenecek)
ON CONFLICT ("RolId", "MenuTanimiId") DO NOTHING;

DO $$
DECLARE
    menu_adet integer := (SELECT count(*) FROM "_Yedek_20261208_01_AmbalajMenu");
BEGIN
    RAISE NOTICE 'Veritabanı: %', current_database();
    RAISE NOTICE 'Yedekte % Ambalaj menü tanımı ve % rol izni var.',
        menu_adet, (SELECT count(*) FROM "_Yedek_20261208_01_AmbalajRolYetki");
    IF menu_adet = 0 THEN
        RAISE NOTICE 'Yedeklenecek eski Ambalaj kodu yok: 51 numaralı betik zaten uygulanmış olabilir; geri alma bu yedekle yapılamaz.';
    END IF;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261208_01_Ambalaj_Sekme_Yedek', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
