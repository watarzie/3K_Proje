-- =====================================================================================
-- 55 · Bütün onay geçmişini görme izni (11 Aralık 2026): onay-gecmisi-tumu (Id 5287, MENU.ONAY_GECMISI_TUMU).
--
-- Onay Geçmişi (Bildirimler → "İşlem Onayları", GET api/onay/gecmis ve detayı) kişiseldir: kullanıcı kendi taleplerini,
-- kendi kararlarını ve onaylayabileceği bekleyen kayıtları görür; başkasının talebine başkasının verdiği karar kimseye
-- görünmüyordu (Admin dahil). Bu izin R'si olan kullanıcıya, kim talep etmiş ya da kim karar vermiş olursa olsun bütün onay
-- kayıtlarını gösterir (kim neyi ne zaman onayladı/reddetti). Salt görüntülemedir; onay/ret yetkisi vermez. Proje
-- görünürlüğü (Y-21) aynı koşulla geçerlidir. Finans PO iş onayı bu izinle genişlemez (detayı Finans tutarı taşır).
-- Şema değişikliği yoktur.
--
-- İzin: kök düzeyin sonuna rotasız düğüm (ri-history-line), kenar menüde görünmez. islem-onay-merkezi altına konmaz: üst
-- düğüm alt düğümün tavanı olduğu için onay merkezi izni N olan rol bu izni kullanamazdı (Onay Geçmişi menü izni istemez).
-- R görüntülemeyi açar; W'nin ayrı karşılığı yoktur (R ile aynı sonucu verir).
--
-- Roller: yalnız düğümün eklendiği çalıştırmada Admin (rol 1) W alır; diğer roller rol yönetiminden eklenir. Sonradan rol
-- yönetiminden değiştirilen ya da kaldırılan izin tekrar çalıştırmada geri gelmez. Sonda rol × seviye dökümü NOTICE olarak
-- yazılır.
--
-- Yıkıcı değildir, tekrar çalıştırılabilir: düğüm varsa eklenmez, verilmiş izne dokunulmaz. 5287 ya da onay-gecmisi-tumu
-- başka bir menü tanımına aitse hiçbir şey değiştirmeden durur. Yalnız MenuTanimlari ve RolYetkileri'ne birer satır yazar.
-- DAĞITIM SIRASI: yeni API'den ÖNCE ya da sonra uygulanabilir; betik yoksa yeni API'de bu izni olmayan herkes Onay Geçmişi'ni
-- bugünkü gibi görür, başka işlem bozulmaz. Eski API çalışırken uygulanabilir (eski API izni okumaz).
-- =====================================================================================
BEGIN;

DO $$
DECLARE
    eklendi boolean := false;
    kok_sira integer;
BEGIN
    IF EXISTS (SELECT 1 FROM "MenuTanimlari"
               WHERE ("Id" = 5287 AND "Kod" <> 'onay-gecmisi-tumu') OR ("Kod" = 'onay-gecmisi-tumu' AND "Id" <> 5287)) THEN
        RAISE EXCEPTION '5287 numaralı menü tanımı veya onay-gecmisi-tumu kodu başka bir kayda ait; betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "LookupYetkiTipleri" WHERE "Deger" = 'W') THEN
        RAISE EXCEPTION 'LookupYetkiTipleri tablosunda W yetki tipi bulunamadı; betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'onay-gecmisi-tumu') THEN
        SELECT COALESCE(max("Sira"), 0) + 1 INTO kok_sira FROM "MenuTanimlari" WHERE "ParentId" IS NULL;
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (5287, 'onay-gecmisi-tumu', 'MENU.ONAY_GECMISI_TUMU', 'ri-history-line', NULL, kok_sira, NULL,
                now() AT TIME ZONE 'Europe/Istanbul', '20261211_02_Onay_Gecmisi_Tumu_Yetkisi.sql');
        eklendi := true;
    END IF;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));

    -- Yalnız düğüm bu çalıştırmada eklendiyse: Admin'den sonradan kaldırılan izin tekrar çalıştırmada geri gelmez.
    IF eklendi THEN
        INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
        SELECT r."Id", 5287, (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
               now() AT TIME ZONE 'Europe/Istanbul', '20261211_02_Onay_Gecmisi_Tumu_Yetkisi.sql'
        FROM "Roller" r
        WHERE r."Id" = 1
          AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" mevcut WHERE mevcut."RolId" = r."Id" AND mevcut."MenuTanimiId" = 5287);
    END IF;
END $$;

DO $$
DECLARE
    satir record;
BEGIN
    FOR satir IN
        SELECT r."Ad" AS rol, tip."Deger" AS seviye
        FROM "RolYetkileri" ry
        JOIN "Roller" r ON r."Id" = ry."RolId"
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId" AND m."Kod" = 'onay-gecmisi-tumu'
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        ORDER BY r."Id"
    LOOP
        RAISE NOTICE 'Rol "%": onay-gecmisi-tumu = %', satir.rol, satir.seviye;
    END LOOP;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261211_02_Onay_Gecmisi_Tumu_Yetkisi', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
