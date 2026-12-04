-- =====================================================================================
-- 47 · 3K Sahası ekranı izni (4 Aralık 2026): uck-saha-gorunumu (Id 5276, MENU.UCK_SAHA_GORUNUMU).
--
-- Grid Sahası'nın 3K karşılığı: 3K'da bulunan (karşılanmış, sevk edilmemiş) ürünler ve 3K karşılama kayıtları (kim, ne
-- zaman, kaç adet), proje tipinden bağımsız tek ekranda; salt görüntüleme (R). Uçlar `GET api/UcK/saha/urunler` ve
-- `GET api/UcK/saha/karsilama`. Şema değişikliği yoktur: karşılama tarihi ve personeli hareket geçmişinden (canlı ve
-- arşiv) okunur; yeni karşılama hareketlerinin açıklamasına uygulama "Karşılanan: N" eki yazar (kolon eklenmez).
--
-- İzin: Sandık Yönetimi (sandik-yonetimi) altına Grid Sahası (5258) gibi rotasız izin düğümü olarak eklenir (Route NULL,
-- Sira kardeşlerin en büyüğünün bir sonrası, ri-archive-drawer-line): kenar menüde görünmez, ekran (/uck-saha) Sandık
-- Yönetimi ve Aktif Projeler listelerinin "Diğer" menüsünden açılır. Yalnız Admin W alır; diğer roller rol yönetiminden eklenir.
--
-- Yıkıcı değildir, tekrar çalıştırılabilir: düğüm varsa eklenmez, verilmiş izin değiştirilmez. sandik-yonetimi yoksa ya da
-- Id veya kod başka bir menü tanımına aitse hiçbir şey değiştirmeden durur. Yalnız MenuTanimlari ve RolYetkileri'ne birer
-- satır yazar; Grid/3K iş tablolarına ve Finans/Ambalaj tablolarına dokunmaz. Yeni API'den önce uygulanır (yoksa ekran
-- bağlantısı görünmez, uçlar 403 döner; başka işlem bozulmaz). Eski API çalışırken uygulanabilir.
-- =====================================================================================
BEGIN;

DO $$
DECLARE
    ust_id integer;
    sira integer;
BEGIN
    SELECT "Id" INTO ust_id FROM "MenuTanimlari" WHERE "Kod" = 'sandik-yonetimi';
    IF ust_id IS NULL THEN
        RAISE EXCEPTION 'sandik-yonetimi menü düğümü bulunamadı; betik durduruldu.';
    END IF;
    IF EXISTS (SELECT 1 FROM "MenuTanimlari"
               WHERE ("Id" = 5276 AND "Kod" <> 'uck-saha-gorunumu') OR ("Kod" = 'uck-saha-gorunumu' AND "Id" <> 5276)) THEN
        RAISE EXCEPTION '5276 numaralı menü tanımı veya uck-saha-gorunumu kodu başka bir kayda ait; betik durduruldu.';
    END IF;
    SELECT COALESCE(max("Sira"), 0) + 1 INTO sira FROM "MenuTanimlari" WHERE "ParentId" = ust_id AND "Kod" <> 'uck-saha-gorunumu';
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'uck-saha-gorunumu') THEN
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (5276, 'uck-saha-gorunumu', 'MENU.UCK_SAHA_GORUNUMU', 'ri-archive-drawer-line', NULL, sira, ust_id,
                now() AT TIME ZONE 'Europe/Istanbul', '20261204_03_UcK_Saha_Gorunumu_Yetkisi.sql');
    END IF;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
END $$;

-- Yalnız Admin W; diğer roller rol yönetiminden eklenir. Verilmiş izin değiştirilmez.
INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
SELECT 1, m."Id", (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
       now() AT TIME ZONE 'Europe/Istanbul', '20261204_03_UcK_Saha_Gorunumu_Yetkisi.sql'
FROM "MenuTanimlari" m
WHERE m."Kod" = 'uck-saha-gorunumu'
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
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId" AND m."Kod" = 'uck-saha-gorunumu'
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        ORDER BY r."Id"
    LOOP
        RAISE NOTICE 'Rol "%": uck-saha-gorunumu = %', satir.rol, satir.seviye;
    END LOOP;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261204_03_UcK_Saha_Gorunumu_Yetkisi', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
