-- =====================================================================================
-- 51 numaralı betiğin (20261208_01_Ambalaj_Sekme_Yetkisine_Gecis.sql) Ambalaj sekme yetkisine geçişini geri alır.
-- Önce geri-alma/20261208_01_Ambalaj_Sekme_Yedek.sql 51'den ÖNCE çalıştırılmış olmalıdır; yedek tabloları yoksa ya da
-- yedekte eski kod yoksa hiçbir şey değişmez ve hata verir.
--
-- ADIMLAR (tek transaction):
--   1) Yedekteki eski Ambalaj menü tanımları (bugün yoksa) aynı kimlik, kod, etiket, sıra ve üst düğümle geri eklenir
--      (üst düğüm önce); bunların rol izinleri yedekteki seviyeyle geri yazılır (sonradan silinmiş rol atlanır).
--   2) 51'in eklediği beş düğüm (5281 ambalaj-sekme-uretim, 5282 ambalaj-sekme-ozel-sandik, 5283 ambalaj-sekme-ic-sandik,
--      5284 ambalaj-sekme-raporlar, 5285 ambalaj-kritik-islem) RolYetkileri kayıtlarıyla birlikte SİLİNİR. 51'den sonra
--      bu düğümlerde verilen ya da değiştirilen izinler kaybolur; eski kodlardaki izinler 51 öncesi yedekteki değerdir.
--   3) 51'in "BetikKayitlari" satırı silinir (durum sorgusu 51'i yeniden izden değerlendirir), kendi satırı yazılır.
--
-- GÜVENLİK: 2. adım yıkıcıdır. Onay, işlemin yapılacağı veritabanının adıdır; betik yalnız bağlı olduğu veritabanının
--   adı onayla aynıysa çalışır, aksi hâlde listeyi yazıp HİÇBİR ŞEY DEĞİŞTİRMEDEN durur (bütün adımlar geri alınır).
--   Önce onaysız çalıştırıp listeyi görün, sonra:
--   psql -d 3K_Db ... -v ON_ERROR_STOP=1 -c "SET uc_k.ambalaj_sekme_geri_al = '3K_Db'" -f <bu dosya>
--   (pgAdmin: sorgu aracını 3K_Db veritabanından açın; aynı pencerede önce SET satırını, sonra bu dosyayı çalıştırın.)
-- Tekrar çalıştırılabilir: geri eklenecek kod ve silinecek sekme düğümü kalmadıysa onay istemez ve hiçbir şey
--   değiştirmez. Yedekteki bir kimlik ya da kod bugün başka bir menü tanımına aitse hiçbir şey değiştirmeden durur.
-- Yalnız MenuTanimlari, RolYetkileri ve BetikKayitlari'na dokunur; Ambalaj, Finans ve Grid/3K iş tablolarına dokunmaz.
-- ESKİ API ile birlikte uygulanır: yeni API yalnız sekme kodlarını ister, geri almadan sonra yeni API'de bütün Ambalaj
--   uçları 403 döner.
-- =====================================================================================
-- Yedek yoksa transaction açılmadan durur (oturum yarım transaction'da kalmaz).
DO $$
BEGIN
    IF to_regclass('"_Yedek_20261208_01_AmbalajMenu"') IS NULL
       OR to_regclass('"_Yedek_20261208_01_AmbalajRolYetki"') IS NULL THEN
        RAISE EXCEPTION 'Yedek tablosu "_Yedek_20261208_01_AmbalajMenu" veya "_Yedek_20261208_01_AmbalajRolYetki" yok; geri alma yapılmadı.';
    END IF;
END $$;

BEGIN;

CREATE TEMP TABLE ambalaj_sekme_dugumleri (id integer PRIMARY KEY, kod text NOT NULL UNIQUE) ON COMMIT DROP;
INSERT INTO ambalaj_sekme_dugumleri VALUES
    (5281, 'ambalaj-sekme-uretim'), (5282, 'ambalaj-sekme-ozel-sandik'), (5283, 'ambalaj-sekme-ic-sandik'),
    (5284, 'ambalaj-sekme-raporlar'), (5285, 'ambalaj-kritik-islem');

-- Geri eklenecek eski düğümler: yedekte olup bugün kimliğiyle bulunmayanlar.
CREATE TEMP TABLE ambalaj_geri_eklenecek ON COMMIT DROP AS
SELECT y.* FROM "_Yedek_20261208_01_AmbalajMenu" y
WHERE NOT EXISTS (SELECT 1 FROM "MenuTanimlari" m WHERE m."Id" = y."Id");

-- Silinecek sekme düğümleri: 51'in eklediği kimlik ve kodla duran düğümler.
CREATE TEMP TABLE ambalaj_sekme_silinecek ON COMMIT DROP AS
SELECT m."Id" AS id, m."Kod" AS kod
FROM "MenuTanimlari" m
JOIN ambalaj_sekme_dugumleri d ON d.id = m."Id" AND d.kod = m."Kod";

DO $$
DECLARE
    onay text := current_setting('uc_k.ambalaj_sekme_geri_al', true);
    cakisan text;
    satir record;
    eklenecek integer := (SELECT count(*) FROM ambalaj_geri_eklenecek);
    silinecek integer := (SELECT count(*) FROM ambalaj_sekme_silinecek);
BEGIN
    RAISE NOTICE 'Veritabanı: %', current_database();
    IF NOT EXISTS (SELECT 1 FROM "_Yedek_20261208_01_AmbalajMenu") THEN
        RAISE EXCEPTION 'Yedekte eski Ambalaj kodu yok (yedek 51''den sonra alınmış olabilir); geri alma yapılmadı.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'ambalaj-uretim-listesi') THEN
        RAISE EXCEPTION 'ambalaj-uretim-listesi menü kökü bulunamadı; geri alma yapılmadı.';
    END IF;
    -- Yedekteki kimlik başka koda ya da yedekteki kod başka kimliğe aitse geri ekleme bir başka tanımı ezerdi.
    SELECT string_agg(format('%s (%s)', m."Id", m."Kod"), ', ' ORDER BY m."Id") INTO cakisan
    FROM "MenuTanimlari" m
    JOIN "_Yedek_20261208_01_AmbalajMenu" y ON y."Id" = m."Id" OR y."Kod" = m."Kod"
    WHERE m."Id" <> y."Id" OR m."Kod" <> y."Kod";
    IF cakisan IS NOT NULL THEN
        RAISE EXCEPTION 'Yedekteki Ambalaj kimliklerinden veya kodlarından biri başka bir menü tanımına ait: %; geri alma yapılmadı.', cakisan;
    END IF;

    IF eklenecek = 0 AND silinecek = 0 THEN
        RAISE NOTICE 'Geri alınacak bir şey yok; eski Ambalaj kodları yerinde, sekme düğümleri yok.';
        RETURN;
    END IF;

    FOR satir IN
        SELECT g."Kod" AS kod,
               coalesce(string_agg(format('%s=%s', r."Ad", tip."Deger"), ', ' ORDER BY r."Id"), '(rol kaydı yok)') AS roller
        FROM ambalaj_geri_eklenecek g
        LEFT JOIN "_Yedek_20261208_01_AmbalajRolYetki" yr ON yr."MenuTanimiId" = g."Id"
        LEFT JOIN "Roller" r ON r."Id" = yr."RolId"
        LEFT JOIN "LookupYetkiTipleri" tip ON tip."Id" = yr."YetkiTipiId"
        GROUP BY g."Kod"
        ORDER BY g."Kod"
    LOOP
        RAISE NOTICE 'Geri eklenecek: % · %', satir.kod, satir.roller;
    END LOOP;
    FOR satir IN
        SELECT s.kod, coalesce(string_agg(format('%s=%s', r."Ad", tip."Deger"), ', ' ORDER BY r."Id"), '(rol kaydı yok)') AS roller
        FROM ambalaj_sekme_silinecek s
        LEFT JOIN "RolYetkileri" ry ON ry."MenuTanimiId" = s.id
        LEFT JOIN "Roller" r ON r."Id" = ry."RolId"
        LEFT JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        GROUP BY s.id, s.kod
        ORDER BY s.id
    LOOP
        RAISE NOTICE 'Silinecek sekme düğümü: % · %', satir.kod, satir.roller;
    END LOOP;
    RAISE NOTICE 'Geri eklenecek eski kod: %, silinecek sekme düğümü: %', eklenecek, silinecek;

    IF onay IS DISTINCT FROM current_database() THEN
        RAISE EXCEPTION 'Onay yok veya bağlı veritabanıyla eşleşmiyor (bağlı veritabanı: "%", onay: "%"). Yukarıdaki % eski kod geri eklenecek, % sekme düğümü rol izinleriyle silinecek; listeyi kontrol edip önce SET uc_k.ambalaj_sekme_geri_al = ''<veritabanı adı>''; çalıştırın.',
            current_database(), coalesce(onay, ''), eklenecek, silinecek;
    END IF;

    -- 1) Eski düğümler: üst düğüm önce (derinliği küçük olandan büyüğe).
    FOR satir IN SELECT * FROM ambalaj_geri_eklenecek ORDER BY "Derinlik", "Id" LOOP
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId",
                                     "CreatedDate", "UpdatedDate", "CreatedBy", "UpdatedBy")
        VALUES (satir."Id", satir."Kod", satir."LabelKey", satir."Icon", satir."Route", satir."Sira", satir."ParentId",
                satir."CreatedDate", satir."UpdatedDate", satir."CreatedBy", satir."UpdatedBy");
    END LOOP;
    -- Yalnız bu çalıştırmada geri eklenen düğümlerin izinleri yazılır: daha önce geri alınmış düğümde yöneticinin sonradan
    -- değiştirdiği izin ezilmez.
    INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "UpdatedDate", "CreatedBy", "UpdatedBy")
    SELECT yr."RolId", yr."MenuTanimiId", yr."YetkiTipiId", yr."CreatedDate", yr."UpdatedDate", yr."CreatedBy", yr."UpdatedBy"
    FROM "_Yedek_20261208_01_AmbalajRolYetki" yr
    WHERE yr."MenuTanimiId" IN (SELECT "Id" FROM ambalaj_geri_eklenecek)
      AND EXISTS (SELECT 1 FROM "Roller" r WHERE r."Id" = yr."RolId")
      AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" ry WHERE ry."RolId" = yr."RolId" AND ry."MenuTanimiId" = yr."MenuTanimiId");

    -- 2) Sekme düğümleri ve izinleri.
    DELETE FROM "RolYetkileri" WHERE "MenuTanimiId" IN (SELECT id FROM ambalaj_sekme_silinecek);
    DELETE FROM "MenuTanimlari" WHERE "Id" IN (SELECT id FROM ambalaj_sekme_silinecek);
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
    RAISE NOTICE '% eski Ambalaj kodu geri eklendi, % sekme düğümü rol izinleriyle silindi.', eklenecek, silinecek;
END $$;

-- Döküm: rol × Ambalaj kökü ve eski kod seviyeleri.
DO $$
DECLARE
    satir record;
BEGIN
    FOR satir IN
        SELECT r."Ad" AS rol, string_agg(format('%s=%s', m."Kod", tip."Deger"), ', ' ORDER BY m."ParentId" NULLS FIRST, m."Sira") AS izinler
        FROM "RolYetkileri" ry
        JOIN "Roller" r ON r."Id" = ry."RolId"
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId"
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        WHERE m."Kod" = 'ambalaj-uretim-listesi' OR m."Id" IN (SELECT "Id" FROM "_Yedek_20261208_01_AmbalajMenu")
        GROUP BY r."Id", r."Ad"
        ORDER BY r."Id"
    LOOP
        RAISE NOTICE 'Rol "%": %', satir.rol, satir.izinler;
    END LOOP;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261208_01_Ambalaj_Sekme_Geri_Al', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;
-- Geçiş geri alındı: kaydı silinir, durum sorgusu 51'i yeniden izden (sekme düğümü var mı) değerlendirir.
DELETE FROM "BetikKayitlari" WHERE "BetikAdi" = '20261208_01_Ambalaj_Sekme_Yetkisine_Gecis';

COMMIT;
