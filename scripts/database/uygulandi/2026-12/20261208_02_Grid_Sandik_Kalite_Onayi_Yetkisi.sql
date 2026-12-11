-- =====================================================================================
-- 52 · Grid'den sandık kalite onayı izni (8 Aralık 2026, C-23): grid-sandik-kalite-onayi (Id 5286,
-- MENU.GRID_SANDIK_KALITE_ONAYI).
--
-- Grid personeli, sandığı şimdiki kapanışında Grid kapattıysa (C-18; SandikDurumOlaylari'nda sandığın Kaynak = 5 (Grid)
-- "Kapandı" olayı ve olay tarihi = Sandiklar.KapanmaTarihi) Grid modülünden kalite kontrol maddelerine sonuç verir, onaylar
-- ve onayı gerekçeyle kaldırır (POST api/Grid/{projeId}/sandiklar/{sandikId}/kalite-maddesi, kalite-onayla,
-- kalite-onayi-kaldir). Kurallar, tablolar ve kayıtlar 3K kalite onayıyla (43, 49, 50; C-17, C-20, C-21) aynıdır; 3K'nın
-- kapattığı ya da 3K'da açılıp yeniden kapanan sandık Grid'den onaylanmaz (409). Pencere verisi ve geçmiş yalnız tipin Grid
-- okuma iznini ister. Şema değişikliği yoktur.
--
-- İzin: kök düzeyin sonuna rotasız işlem düğümü (ri-shield-check-line), kenar menüde görünmez. Grid'den sandık kapatma
-- (45, Id 5274) ve 3K kalite onayı (43, Id 5273) gibi proje tipinden bağımsız tek koddur ve sandığın gerçek proje tipinin
-- Grid okuma iznine (grid-modulu / saha-grid-modulu / yedek-grid-modulu R) AND olarak eklenir. Tipe bağlı Grid düğümleri
-- ayrı üst düğümlerdedir; üst düğüm tavan olduğu için birinin altına konsaydı öteki tiplerin Grid personeli bu izni
-- kullanamazdı. W işlem yapar; R'nin karşılığı yoktur.
--
-- Roller: yalnız düğümün eklendiği çalıştırmada Admin (rol 1) W ve grid-sandik-kapat izninde W'si olan diğer roller W alır
-- (Grid'de sandık kapatan bölüm onay da verebilsin). Sonradan rol yönetiminden değiştirilen ya da kaldırılan izin tekrar
-- çalıştırmada geri gelmez; sonradan grid-sandik-kapat W'si verilen rol bu izni kendiliğinden almaz. Sonda rol × seviye
-- dökümü NOTICE olarak yazılır.
--
-- Önkoşul: 43 (SandikKaliteOnaylari), 45 (grid-sandik-kapat), 49 (SandikKaliteKontrolMaddeleri.MaddeTanimId) ve 50
-- (SandikKaliteKontrolMaddeleri.Sonuc) uygulanmış olmalıdır; değilse betik anlaşılır bir hatayla durur, hiçbir şey
-- değişmez. 5286 ya da grid-sandik-kalite-onayi başka bir menü tanımına aitse de durur.
--
-- Yıkıcı değildir, tekrar çalıştırılabilir: düğüm varsa eklenmez, verilmiş izne dokunulmaz. Yalnız MenuTanimlari ve
-- RolYetkileri'ne yazar; Grid/3K iş tablolarına ve Finans/Ambalaj tablolarına dokunmaz. DAĞITIM SIRASI: 51'den sonra, yeni
-- API'den ÖNCE (yoksa Grid kalite işlem uçları 403 döner; başka işlem bozulmaz). Eski API çalışırken uygulanabilir.
-- =====================================================================================
BEGIN;

DO $$
BEGIN
    IF to_regclass('"SandikKaliteOnaylari"') IS NULL THEN
        RAISE EXCEPTION '43 numaralı betik (20261128_02_Sandik_Kalite_Onayi) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-sandik-kapat') THEN
        RAISE EXCEPTION '45 numaralı betik (20261204_01_Grid_Sandik_Kapat_Yetkisi) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF to_regclass('"SandikKaliteKontrolMaddeleri"') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns
                      WHERE table_schema = current_schema() AND table_name = 'SandikKaliteKontrolMaddeleri'
                        AND column_name = 'MaddeTanimId') THEN
        RAISE EXCEPTION '49 numaralı betik (20261206_01_Sandik_Kalite_Kontrol_Maddeleri) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = current_schema() AND table_name = 'SandikKaliteKontrolMaddeleri'
                     AND column_name = 'Sonuc') THEN
        RAISE EXCEPTION '50 numaralı betik (20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "LookupYetkiTipleri" WHERE "Deger" = 'W') THEN
        RAISE EXCEPTION 'W yetki tipi (LookupYetkiTipleri) bulunamadı; betik durduruldu.';
    END IF;
    IF EXISTS (SELECT 1 FROM "MenuTanimlari"
               WHERE ("Id" = 5286 AND "Kod" <> 'grid-sandik-kalite-onayi')
                  OR ("Kod" = 'grid-sandik-kalite-onayi' AND "Id" <> 5286)) THEN
        RAISE EXCEPTION '5286 numaralı menü tanımı veya grid-sandik-kalite-onayi kodu başka bir kayda ait; betik durduruldu.';
    END IF;
END $$;

DO $$
DECLARE
    sira integer;
BEGIN
    SELECT COALESCE(max("Sira"), 0) + 1 INTO sira FROM "MenuTanimlari"
    WHERE "ParentId" IS NULL AND "Kod" <> 'grid-sandik-kalite-onayi';
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-sandik-kalite-onayi') THEN
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (5286, 'grid-sandik-kalite-onayi', 'MENU.GRID_SANDIK_KALITE_ONAYI', 'ri-shield-check-line', NULL, sira, NULL,
                now() AT TIME ZONE 'Europe/Istanbul', '20261208_02_Grid_Sandik_Kalite_Onayi_Yetkisi.sql');
        -- Yalnız düğümün eklendiği çalıştırmada: Admin W ve Grid'den sandık kapatma izninde W'si olan diğer roller W.
        INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
        SELECT r."Id", 5286, (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
               now() AT TIME ZONE 'Europe/Istanbul', '20261208_02_Grid_Sandik_Kalite_Onayi_Yetkisi.sql'
        FROM "Roller" r
        WHERE (r."Id" = 1 OR EXISTS (
                  SELECT 1 FROM "RolYetkileri" ry
                  JOIN "MenuTanimlari" kapat ON kapat."Id" = ry."MenuTanimiId" AND kapat."Kod" = 'grid-sandik-kapat'
                  JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId" AND tip."Deger" = 'W'
                  WHERE ry."RolId" = r."Id"))
          AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" mevcut WHERE mevcut."RolId" = r."Id" AND mevcut."MenuTanimiId" = 5286);
    END IF;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
END $$;

DO $$
DECLARE
    satir record;
BEGIN
    FOR satir IN
        SELECT r."Ad" AS rol, tip."Deger" AS seviye
        FROM "RolYetkileri" ry
        JOIN "Roller" r ON r."Id" = ry."RolId"
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId" AND m."Kod" = 'grid-sandik-kalite-onayi'
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        ORDER BY r."Id"
    LOOP
        RAISE NOTICE 'Rol "%": grid-sandik-kalite-onayi = %', satir.rol, satir.seviye;
    END LOOP;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261208_02_Grid_Sandik_Kalite_Onayi_Yetkisi', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
