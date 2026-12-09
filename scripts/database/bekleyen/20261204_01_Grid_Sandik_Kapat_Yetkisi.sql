-- =====================================================================================
-- 45 · Grid'den sandık kapatma izni (4 Aralık 2026): grid-sandik-kapat (Id 5274, MENU.GRID_SANDIK_KAPAT).
--
-- Grid personeli, içindeki bütün ürünler (her içerik satırı çekiye bağlı ve satırın Grid durumu Grid Kapandı) olan sandığı
-- Grid modülünden 3K'nın normal Kapandı durumuna alır (C-18). Kapanma tarihi yazılır; açılış/kapanış olayı "Grid" kaynağıyla
-- (SandikDurumOlaylari.Kaynak = 5) kaydedilir. Kaynak kolonu smallint'tir ve değer kısıtı yoktur; yeni değer için şema
-- değişikliği gerekmez. Grid'den geri açma ve otomatik kapanma yoktur.
--
-- İzin: kök düzeyin sonuna rotasız işlem düğümü (ri-lock-line), kenar menüde görünmez. Sandık kalite onayı (43, Id 5273)
-- gibi proje tipinden bağımsız tek koddur ve sandığın gerçek proje tipinin Grid okuma iznine (grid-modulu /
-- saha-grid-modulu / yedek-grid-modulu R) AND olarak eklenir. Tipe bağlı Grid düğümleri ayrı üst düğümlerdedir
-- (grid-modulu Sandık Yönetimi'nin, saha-grid-modulu Saha Yönetimi'nin altında); üst düğüm tavan olduğu için birinin altına
-- konsaydı öteki tiplerin Grid personeli bu izni yalnız o üst düğümün iznini de alarak kullanabilirdi. W kapatır.
-- Yalnız Admin W; diğer roller rol yönetiminden eklenir.
--
-- Yıkıcı değildir, tekrar çalıştırılabilir: düğüm varsa eklenmez, verilmiş izin değiştirilmez. Id veya kod başka bir menü
-- tanımına aitse hiçbir şey değiştirmeden durur. Yalnız MenuTanimlari ve RolYetkileri'ne birer satır yazar; Grid/3K iş
-- tablolarına ve Finans/Ambalaj tablolarına dokunmaz. Yeni API'den önce uygulanır (yoksa uç 403 döner; başka işlem
-- bozulmaz). Eski API çalışırken uygulanabilir.
-- =====================================================================================
BEGIN;

DO $$
DECLARE
    sira integer;
BEGIN
    IF EXISTS (SELECT 1 FROM "MenuTanimlari"
               WHERE ("Id" = 5274 AND "Kod" <> 'grid-sandik-kapat') OR ("Kod" = 'grid-sandik-kapat' AND "Id" <> 5274)) THEN
        RAISE EXCEPTION '5274 numaralı menü tanımı veya grid-sandik-kapat kodu başka bir kayda ait; betik durduruldu.';
    END IF;
    SELECT COALESCE(max("Sira"), 0) + 1 INTO sira FROM "MenuTanimlari" WHERE "ParentId" IS NULL AND "Kod" <> 'grid-sandik-kapat';
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'grid-sandik-kapat') THEN
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (5274, 'grid-sandik-kapat', 'MENU.GRID_SANDIK_KAPAT', 'ri-lock-line', NULL, sira, NULL,
                now() AT TIME ZONE 'Europe/Istanbul', '20261204_01_Grid_Sandik_Kapat_Yetkisi.sql');
    END IF;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
END $$;

-- Yalnız Admin W; diğer roller rol yönetiminden eklenir. Verilmiş izin değiştirilmez.
INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
SELECT 1, m."Id", (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
       now() AT TIME ZONE 'Europe/Istanbul', '20261204_01_Grid_Sandik_Kapat_Yetkisi.sql'
FROM "MenuTanimlari" m
WHERE m."Kod" = 'grid-sandik-kapat'
  AND EXISTS (SELECT 1 FROM "Roller" WHERE "Id" = 1)
  AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" mevcut WHERE mevcut."RolId" = 1 AND mevcut."MenuTanimiId" = m."Id");

DO $$
DECLARE
    satir record;
BEGIN
    FOR satir IN
        SELECT r."Ad" AS rol, tip."Deger" AS seviye
        FROM "RolYetkileri" ry
        JOIN "Roller" r ON r."Id" = ry."RolId"
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId" AND m."Kod" = 'grid-sandik-kapat'
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        ORDER BY r."Id"
    LOOP
        RAISE NOTICE 'Rol "%": grid-sandik-kapat = %', satir.rol, satir.seviye;
    END LOOP;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261204_01_Grid_Sandik_Kapat_Yetkisi', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
