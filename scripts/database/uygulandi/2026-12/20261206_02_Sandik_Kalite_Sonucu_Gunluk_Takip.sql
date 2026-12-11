-- =====================================================================================
-- 50 · Kalite kontrol maddesi sonucu ve Günlük Sandık Takibi (6 Aralık 2026, C-21, C-22, R-10).
--
-- 1) SandikKaliteKontrolMaddeleri (49): madde kaydı artık bir sonuç taşır.
--    - "Sonuc" smallint NOT NULL DEFAULT 1: 1 Uygun, 2 Uygun değil (SandikKaliteMaddeSonucu). Var olan bütün kayıtlar
--      (49'un geri doldurması ve elle işaretler) Uygun olur; tik modelinde işaret "uygun" demekti.
--    - "UygunsuzlukAciklamasi" varchar(500): yalnız ve her zaman Uygun değil sonucunda dolu
--      (CK_SandikKaliteKontrolMaddeleri_Uygunsuzluk_Aciklama).
--    - Kaldırma türü 5 "sonuç değişti" eklenir: CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId tanımında 5 yoksa (49'un
--      1–4 kısıtı) aynı adla 1–5 olarak yeniden kurulur; 5'i zaten içeriyorsa dokunulmaz. Sonuç değişince eski kayıt bu türle kapanır, yeni kayıt açılır (geçmiş silinmez). Kalite onayı
--      tablosunun CHECK'i (1–4) değişmez: onay kaydına 5 yazılamaz.
-- 2) IX_SandikKaliteOnaylari_OnayTarihi: Günlük Sandık Takibi'nin "onay alan" listesi ve sayacı onay tarihine göre arar.
-- 3) İzin: gunluk-sandik-takibi (Id 5280, MENU.GUNLUK_SANDIK_TAKIBI, Route /gunluk-sandik-takibi, ri-calendar-check-line),
--    Sandık Yönetimi (sandik-yonetimi) altında kenar menü öğesi; Sira kardeşlerin en büyüğünün bir sonrası. R ekranı,
--    sayaçları, listeleri, salt okunur kalite detayını ve PDF/Excel raporunu açar; W'nin bu ekranda işlemi yoktur. Proje
--    tipinden bağımsız tek koddur. Yalnız düğümün eklendiği çalıştırmada: Admin (rol 1) W, sandik-kalite-onayi izninde R
--    ya da W'si olan diğer roller R alır. Sonradan rol yönetiminden değiştirilen izin tekrar çalıştırmada geri gelmez.
--    Sonda rol × seviye listesi yazılır; sandik-yonetimi izni N ya da hiç olmayan rolün R/W'si etkisizdir (üst düğüm
--    tavandır) ve ayrıca "UYARI" satırıyla bildirilir; bu rollere sandik-yonetimi R'yi rol yönetiminden verin.
--
-- 49 numaralı betik (20261206_01_Sandik_Kalite_Kontrol_Maddeleri) önce uygulanmış olmalıdır; yoksa betik anlaşılır bir
-- hatayla durur, hiçbir şey değişmez. 5280 ya da gunluk-sandik-takibi başka bir menü tanımına aitse de durur.
-- Yıkıcı değildir, tekrar çalıştırılabilir: kolon/kısıt/indeks/düğüm varsa eklenmez (KaldirmaTuruId kısıtı yalnız
-- tanımında 5 yoksa yeniden kurulur; tekrar çalıştırmada hiçbir şey değişmez), veri silinmez. Kolon ekleme ve kısıtlar SandikKaliteKontrolMaddeleri'ni,
-- indeks SandikKaliteOnaylari'nı kısa süre yazmaya kapatır (küçük tablolar; kilit 5 sn içinde alınamazsa betik durur,
-- hiçbir şey değişmez, tekrar çalıştırılır). Grid/3K iş tablolarına ve Finans/Ambalaj tablolarına dokunmaz.
--
-- DAĞITIM SIRASI: 43 → 49 → 50 → yeni API, hepsi aynı dağıtımda. YENİ API'DEN ÖNCE uygulanır: yeni API madde
-- kayıtlarını "Sonuc" kolonuyla okur (kolon yoksa sandık listesi, kalite penceresi ve onay işlemleri hata verir; izin
-- yoksa Günlük Sandık Takibi uçları 403). 49'lu ama 50'siz API canlıya çıkmamalıdır. Eski API çalışırken uygulanabilir:
-- varsayılan 1 sayesinde eski API'nin yazdığı kayıt Uygun olur ve CHECK'leri sağlar.
-- =====================================================================================
BEGIN;

DO $$
BEGIN
    IF to_regclass('"SandikKaliteKontrolMaddeleri"') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns
                      WHERE table_schema = current_schema() AND table_name = 'SandikKaliteKontrolMaddeleri'
                        AND column_name = 'MaddeTanimId') THEN
        RAISE EXCEPTION '49 numaralı betik (20261206_01_Sandik_Kalite_Kontrol_Maddeleri) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'sandik-yonetimi') THEN
        RAISE EXCEPTION 'sandik-yonetimi menü düğümü bulunamadı; betik durduruldu.';
    END IF;
    IF EXISTS (SELECT 1 FROM "MenuTanimlari"
               WHERE ("Id" = 5280 AND "Kod" <> 'gunluk-sandik-takibi') OR ("Kod" = 'gunluk-sandik-takibi' AND "Id" <> 5280)) THEN
        RAISE EXCEPTION '5280 numaralı menü tanımı veya gunluk-sandik-takibi kodu başka bir kayda ait; betik durduruldu.';
    END IF;
END $$;

-- Kolon ve kısıtlar tabloları kısa süre kilitler; yoğun yazmada uzun beklemek yerine durur.
SET LOCAL lock_timeout = '5s';

-- ===== Madde sonucu =====
ALTER TABLE "SandikKaliteKontrolMaddeleri" ADD COLUMN IF NOT EXISTS "Sonuc" smallint NOT NULL DEFAULT 1;
ALTER TABLE "SandikKaliteKontrolMaddeleri" ADD COLUMN IF NOT EXISTS "UygunsuzlukAciklamasi" character varying(500);

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conrelid = '"SandikKaliteKontrolMaddeleri"'::regclass AND conname = 'CK_SandikKaliteKontrolMaddeleri_Sonuc') THEN
        ALTER TABLE "SandikKaliteKontrolMaddeleri"
            ADD CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_Sonuc" CHECK ("Sonuc" IN (1, 2));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conrelid = '"SandikKaliteKontrolMaddeleri"'::regclass AND conname = 'CK_SandikKaliteKontrolMaddeleri_Uygunsuzluk_Aciklama') THEN
        ALTER TABLE "SandikKaliteKontrolMaddeleri"
            ADD CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_Uygunsuzluk_Aciklama"
            CHECK (("Sonuc" = 2) = ("UygunsuzlukAciklamasi" IS NOT NULL));
    END IF;
END $$;

-- Kaldırma türü 5 (sonuç değişti) yalnız madde tablosunda. Kısıt yalnız tanımında 5 yoksa (49'un 1–4 kısıtı ya da hiç
-- yoksa) aynı adla yeniden kurulur: tekrar çalıştırma kısıtı düşürüp tabloyu yeniden taramaz. PostgreSQL IN listesini
-- "= ANY (ARRAY[1, 2, 3, 4, 5])" olarak saklar; sütun adında rakam olmadığı için 5'i tek sayı olarak aramak yeter.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conrelid = '"SandikKaliteKontrolMaddeleri"'::regclass
                     AND conname = 'CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId'
                     AND pg_get_constraintdef(oid) ~ '\m5\M') THEN
        ALTER TABLE "SandikKaliteKontrolMaddeleri" DROP CONSTRAINT IF EXISTS "CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId";
        ALTER TABLE "SandikKaliteKontrolMaddeleri"
            ADD CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId" CHECK ("KaldirmaTuruId" IN (1, 2, 3, 4, 5));
    END IF;
END $$;

-- ===== Onay tarihi indeksi =====
CREATE INDEX IF NOT EXISTS "IX_SandikKaliteOnaylari_OnayTarihi" ON "SandikKaliteOnaylari" ("OnayTarihi");

-- ===== İzin: gunluk-sandik-takibi (Sandık Yönetimi altında, rotalı) =====
DO $$
DECLARE
    ust_id integer;
    sira integer;
BEGIN
    SELECT "Id" INTO ust_id FROM "MenuTanimlari" WHERE "Kod" = 'sandik-yonetimi';
    SELECT COALESCE(max("Sira"), 0) + 1 INTO sira FROM "MenuTanimlari" WHERE "ParentId" = ust_id AND "Kod" <> 'gunluk-sandik-takibi';
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'gunluk-sandik-takibi') THEN
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (5280, 'gunluk-sandik-takibi', 'MENU.GUNLUK_SANDIK_TAKIBI', 'ri-calendar-check-line', '/gunluk-sandik-takibi',
                sira, ust_id, now() AT TIME ZONE 'Europe/Istanbul', '20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip.sql');
        -- Yalnız düğümün eklendiği çalıştırmada: Admin W, kalite onayı izni (R ya da W) olan diğer roller R.
        INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
        SELECT 1, 5280, (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
               now() AT TIME ZONE 'Europe/Istanbul', '20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip.sql'
        WHERE EXISTS (SELECT 1 FROM "Roller" WHERE "Id" = 1)
          AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" WHERE "RolId" = 1 AND "MenuTanimiId" = 5280);
        INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
        SELECT DISTINCT ry."RolId", 5280, (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'R'),
               now() AT TIME ZONE 'Europe/Istanbul', '20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip.sql'
        FROM "RolYetkileri" ry
        JOIN "MenuTanimlari" kalite ON kalite."Id" = ry."MenuTanimiId" AND kalite."Kod" = 'sandik-kalite-onayi'
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId" AND tip."Deger" IN ('R', 'W')
        WHERE NOT EXISTS (SELECT 1 FROM "RolYetkileri" mevcut WHERE mevcut."RolId" = ry."RolId" AND mevcut."MenuTanimiId" = 5280);
    END IF;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
END $$;

DO $$
DECLARE
    satir record;
    uygun integer;
BEGIN
    SELECT count(*) INTO uygun FROM "SandikKaliteKontrolMaddeleri" WHERE "Sonuc" = 1;
    RAISE NOTICE 'Kontrol maddesi kayıtları: % Uygun (sonuç kolonu öncesi kayıtlar dahil).', uygun;
    -- Üst düğüm (sandik-yonetimi) tavandır: onun izni N ya da hiç yoksa bu düğümün R/W'si etkisizdir; ayrıca uyarılır.
    FOR satir IN
        SELECT r."Ad" AS rol, tip."Deger" AS seviye, ust_tip."Deger" AS ust_seviye
        FROM "RolYetkileri" ry
        JOIN "Roller" r ON r."Id" = ry."RolId"
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId" AND m."Kod" = 'gunluk-sandik-takibi'
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        LEFT JOIN "RolYetkileri" ust_ry ON ust_ry."RolId" = ry."RolId" AND ust_ry."MenuTanimiId" = m."ParentId"
        LEFT JOIN "LookupYetkiTipleri" ust_tip ON ust_tip."Id" = ust_ry."YetkiTipiId"
        ORDER BY r."Id"
    LOOP
        RAISE NOTICE 'Rol "%": gunluk-sandik-takibi = %', satir.rol, satir.seviye;
        IF satir.seviye IN ('R', 'W') AND COALESCE(satir.ust_seviye, 'N') = 'N' THEN
            RAISE NOTICE 'UYARI: Rol "%": sandik-yonetimi izni % olduğu için gunluk-sandik-takibi % etkisiz (üst düğüm izni yok); rol yönetiminden sandik-yonetimi R verin.',
                satir.rol, COALESCE(satir.ust_seviye, 'yok'), satir.seviye;
        END IF;
    END LOOP;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
