-- =====================================================================================
-- 49 · Sandık kalite kontrol maddeleri (6 Aralık 2026, C-20): kalite kontrol personelinin sandıkta işaretlediği kontrol
-- maddeleri; madde listesi parametriktir. Bütün aktif maddeler geçerli işaretliyken sandık Kapandı ise kalite onayı (43,
-- SandikKaliteOnaylari) yazılır.
--
-- 1) KaliteKontrolMaddeTanimlari: bütün proje tipleri için ortak madde listesi. Başlık (zorunlu, en fazla 200), açıklama
--    (isteğe bağlı, en fazla 1000), sıra (aktifler arasında 1'den), aktif mi (kaldırma = pasifleştirme; tanım silinmez)
--    ve denetim alanları. Tablo boşsa beş başlangıç maddesi (Id 1–5, sıra 1–5) yazılır; dolu tabloya dokunulmaz.
-- 2) SandikKaliteKontrolMaddeleri: sandık başına madde işareti. Madde tanımı (KaliteKontrolMaddeTanimlari, RESTRICT) ve
--    işaret anındaki başlığın kopyası, işaretleyen (Kullanicilar, RESTRICT), işaret tarihi ve işaret anındaki sandık
--    kapanma tarihi kopyası (sandık açıkken işaretlendiyse boş); kapanınca kaldıran (yalnız iz, FK yok), kaldırma tarihi,
--    türü (1 elle kaldırıldı, 2 geçersizleşti, 3 içerik değişti, 4 düzeltmeye açıldı; SandikKaliteOnayKaldirmaTuru ile
--    aynı) ve elle kaldırma gerekçesi (en fazla 500). Kaldırma tarihi ve türü birlikte dolar. Bir sandıkta her maddenin
--    aynı anda tek açık kaydı olur (kısmi benzersiz IX_SandikKaliteKontrolMaddeleri_SandikId_MaddeTanimId_Aktif);
--    filtresiz IX_SandikKaliteKontrolMaddeleri_SandikId sandık silinince CASCADE'in kapalı kayıtları da bulması içindir.
--    Sandık silinirse kayıtları da silinir. Geçerlilik uygulamada hesaplanır (sandık açılınca ya da içeriği değişince düşer).
-- 3) İzin: sandik-kalite-maddeleri (Id 5279, MENU.SANDIK_KALITE_MADDELERI, rotasız, ri-list-check-2, kök düzeyin sonuna;
--    kenar menüde görünmez). W madde listesini yönetir (ekle, düzenle, sırala, kaldır), R tanımları okur. Proje tipinden
--    bağımsız tek koddur (kalite onayı 5273 gibi kökte). Yalnız Admin W; diğer roller rol yönetiminden eklenir.
-- 4) Geri doldurma: GEÇERLİ kalite onayı olan (kayıt açık, sandık Kapandı ya da Sevk Edildi ve onaydaki kapanma tarihi
--    sandığınkiyle aynı; uygulamadaki SandikKaliteOnayKurali.GecerliMi) her sandığa bütün aktif maddeler yazılır; onaydaki
--    kapanma tarihi, onaylayan, onay tarihi ve tanımın başlığı kopyalanır. Böylece onaylı sandık N/N görünür. Bayat (sandık
--    sonradan açılmış) onayın sandığı doldurulmaz. Yalnız hiç madde kaydı olmayan sandıklar doldurulur: tekrar çalıştırma
--    ve betikten sonra uygulamanın yazdığı ya da kaldırdığı maddeler değişmez.
--
-- 43 numaralı betik (SandikKaliteOnaylari) önce uygulanmış olmalıdır; yoksa betik anlaşılır bir hatayla durur. Madde
-- tablosu betiğin ilk taslağıyla (sabit MaddeNo kolonu) kurulmuşsa da hiçbir şey değiştirmeden durur.
-- Yıkıcı değildir, tekrar çalıştırılabilir: tablo/kısıt/indeks/izin varsa eklenmez, verilmiş izin değiştirilmez, dolu
-- tanım tablosuna tohum yazılmaz. Yalnız yeni tablolar ve MenuTanimlari/RolYetkileri'ne birer satır ekler; yeni tablonun
-- Sandiklar ve Kullanicilar'a kurduğu FK bu tabloları kısa süre yazmaya kapatır (boş tabloda anlıktır; kilit 5 sn içinde
-- alınamazsa betik durur, hiçbir şey değişmez, tekrar çalıştırılır). Var olan sandık, onay ve hareket kayıtlarına dokunmaz.
-- YENİ API'DEN ÖNCE uygulanır: yeni API sandık listesinde, kalite onayı işlemlerinde ve kontrol maddesi uçlarında bu
-- tabloları okur (tablo yoksa bunlar hata verir; içerik kaydetmeleri bozulmaz, commit sonrası onay/madde düşürmesi Error
-- loglanır; izin yoksa tanım uçları 403). Eski API çalışırken uygulanabilir (tabloları okumaz). Betik tekrar
-- çalıştırılınca yalnız hâlâ hiç madde kaydı olmayan ve geçerli onayı bulunan sandıklar doldurulur; 43 ile 49 arasında
-- 43'lü (madde bilmeyen) API çalıştırılmamalıdır: o API'nin içerik değişikliğinde onayı kapatıp maddeyi bırakması ya da
-- madde kaydı olan sandığa onay vermesi betikle düzeltilmez. Finans/Ambalaj tablosuna dokunmaz.
-- =====================================================================================
BEGIN;
DO $$
BEGIN
    IF to_regclass('"SandikKaliteOnaylari"') IS NULL THEN
        RAISE EXCEPTION '43 numaralı betik (20261128_02_Sandik_Kalite_Onayi) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu.';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = current_schema() AND table_name = 'SandikKaliteKontrolMaddeleri' AND column_name = 'MaddeNo') THEN
        RAISE EXCEPTION 'SandikKaliteKontrolMaddeleri tablosu betiğin ilk taslağıyla (MaddeNo) kurulmuş; bu sürüm madde tanımı kimliği kullanır. Betik durduruldu, hiçbir şey değişmedi.';
    END IF;
    IF EXISTS (SELECT 1 FROM "MenuTanimlari"
               WHERE ("Id" = 5279 AND "Kod" <> 'sandik-kalite-maddeleri') OR ("Kod" = 'sandik-kalite-maddeleri' AND "Id" <> 5279)) THEN
        RAISE EXCEPTION '5279 numaralı menü tanımı veya sandik-kalite-maddeleri kodu başka bir kayda ait; betik durduruldu.';
    END IF;
END $$;

-- Yeni tablonun FK'leri Sandiklar ve Kullanicilar'ı kısa süre kilitler; yoğun yazmada uzun beklemek yerine durur.
SET LOCAL lock_timeout = '5s';

-- ===== Kalite kontrol maddesi tanımları =====
CREATE TABLE IF NOT EXISTS "KaliteKontrolMaddeTanimlari" (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY,
    "Baslik" character varying(200) NOT NULL,
    "Aciklama" character varying(1000),
    "Sira" integer NOT NULL,
    "AktifMi" boolean NOT NULL,
    "CreatedDate" timestamp without time zone NOT NULL,
    "UpdatedDate" timestamp without time zone,
    "CreatedBy" text,
    "UpdatedBy" text,
    CONSTRAINT "PK_KaliteKontrolMaddeTanimlari" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_KaliteKontrolMaddeTanimlari_Sira" CHECK ("Sira" >= 1),
    CONSTRAINT "CK_KaliteKontrolMaddeTanimlari_Baslik" CHECK (btrim("Baslik") <> '')
);

-- Başlangıç listesi yalnız tablo boşken yazılır (sonradan düzenlenen liste tekrar çalıştırmada değişmez).
INSERT INTO "KaliteKontrolMaddeTanimlari" ("Id", "Baslik", "Aciklama", "Sira", "AktifMi", "CreatedDate", "CreatedBy")
SELECT t.id, t.baslik, t.aciklama, t.id, TRUE, now() AT TIME ZONE 'Europe/Istanbul', '20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql'
FROM (VALUES
    (1, 'Proje doğrulama ve ürün hazırlığı',
        'Sandığa alınan her ürünün ilgili projeye ait olduğu proje ambalaj listesine göre doğrulandı. Varsa gerekli tadilatlar ambalaj öncesinde tamamlandı.'),
    (2, 'Malzeme, ambalajlama ve sabitleme',
        'Ambalaj malzemeleri kontrol edildi. Kullanılan kerestelerde kaliteyi etkileyen kusur bulunmadı. Ürünler uygun şekilde ambalajlandı ve sandık içinde sabitlendi.'),
    (3, 'Fotoğraf ve arşiv',
        'Sandıktaki her ürünün yeterli sayıda ve net fotoğrafı çekildi. Fotoğraflar doğru sandık kaydına veya klasörüne arşivlendi.'),
    (4, 'Sandık kapatma ve dış kontrol',
        'Sandık uygun şekilde kapatıldı. Dış yüzeyde çıkıntılı çivi, çakılmamış veya gevşek tahta ya da kaliteyi düşüren benzer bir kusur bulunmadı.'),
    (5, 'Mühür ve ISPM 15 kontrolü',
        'Gerekli sandık mühürleri vuruldu. ISPM 15 işaretlerinin doğru konumda, yeterli sayıda ve okunaklı olduğu kontrol edildi.')
) AS t(id, baslik, aciklama)
WHERE NOT EXISTS (SELECT 1 FROM "KaliteKontrolMaddeTanimlari");
-- Açık kimlikle yazılan tohumdan sonra uygulamanın eklediği tanım 6'dan başlar.
SELECT setval(pg_get_serial_sequence('"KaliteKontrolMaddeTanimlari"', 'Id'),
              GREATEST((SELECT max("Id") FROM "KaliteKontrolMaddeTanimlari"), 1));

-- ===== Sandık kalite kontrol maddeleri =====
CREATE TABLE IF NOT EXISTS "SandikKaliteKontrolMaddeleri" (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY,
    "SandikId" integer NOT NULL,
    "MaddeTanimId" integer NOT NULL,
    "MaddeBasligi" character varying(200) NOT NULL,
    "KapanmaTarihi" timestamp without time zone,
    "IsaretleyenKullaniciId" integer NOT NULL,
    "IsaretTarihi" timestamp without time zone NOT NULL,
    "KaldiranKullaniciId" integer,
    "KaldirmaTarihi" timestamp without time zone,
    "KaldirmaTuruId" integer,
    "KaldirmaGerekcesi" character varying(500),
    "CreatedDate" timestamp without time zone NOT NULL,
    "UpdatedDate" timestamp without time zone,
    "CreatedBy" text,
    "UpdatedBy" text,
    CONSTRAINT "PK_SandikKaliteKontrolMaddeleri" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId" CHECK ("KaldirmaTuruId" IN (1, 2, 3, 4)),
    CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_Kaldirma_Birlikte" CHECK (("KaldirmaTarihi" IS NULL) = ("KaldirmaTuruId" IS NULL)),
    CONSTRAINT "FK_SandikKaliteKontrolMaddeleri_Sandiklar_SandikId" FOREIGN KEY ("SandikId") REFERENCES "Sandiklar" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_SandikKaliteKontrolMaddeleri_Kullanicilar_Isaretleyen" FOREIGN KEY ("IsaretleyenKullaniciId") REFERENCES "Kullanicilar" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_SandikKaliteKontrolMaddeleri_MaddeTanimlari" FOREIGN KEY ("MaddeTanimId") REFERENCES "KaliteKontrolMaddeTanimlari" ("Id") ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS "IX_SandikKaliteKontrolMaddeleri_IsaretleyenKullaniciId" ON "SandikKaliteKontrolMaddeleri" ("IsaretleyenKullaniciId");
CREATE INDEX IF NOT EXISTS "IX_SandikKaliteKontrolMaddeleri_MaddeTanimId" ON "SandikKaliteKontrolMaddeleri" ("MaddeTanimId");
-- Filtresiz indeks: sandık silinince CASCADE kapalı kayıtları da bu indeksle bulur (kısmi indeks onları içermez).
CREATE INDEX IF NOT EXISTS "IX_SandikKaliteKontrolMaddeleri_SandikId" ON "SandikKaliteKontrolMaddeleri" ("SandikId");
CREATE UNIQUE INDEX IF NOT EXISTS "IX_SandikKaliteKontrolMaddeleri_SandikId_MaddeTanimId_Aktif"
    ON "SandikKaliteKontrolMaddeleri" ("SandikId", "MaddeTanimId") WHERE "KaldirmaTarihi" IS NULL;

-- ===== İzin: sandik-kalite-maddeleri (kök düzeyin sonuna, rotasız) =====
DO $$
DECLARE
    sira integer;
BEGIN
    SELECT COALESCE(max("Sira"), 0) + 1 INTO sira FROM "MenuTanimlari" WHERE "ParentId" IS NULL AND "Kod" <> 'sandik-kalite-maddeleri';
    IF NOT EXISTS (SELECT 1 FROM "MenuTanimlari" WHERE "Kod" = 'sandik-kalite-maddeleri') THEN
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (5279, 'sandik-kalite-maddeleri', 'MENU.SANDIK_KALITE_MADDELERI', 'ri-list-check-2', NULL, sira, NULL,
                now() AT TIME ZONE 'Europe/Istanbul', '20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql');
        -- Yalnız düğümün eklendiği çalıştırmada Admin W verilir; sonradan rol yönetiminden kaldırılan izin geri gelmez.
        INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
        SELECT 1, 5279, (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
               now() AT TIME ZONE 'Europe/Istanbul', '20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql'
        WHERE EXISTS (SELECT 1 FROM "Roller" WHERE "Id" = 1)
          AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" WHERE "RolId" = 1 AND "MenuTanimiId" = 5279);
    END IF;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
END $$;

-- ===== Geri doldurma: geçerli kalite onaylarının sandıklarına bütün aktif maddeler =====
-- Bir sandıkta tek açık onay vardır (IX_SandikKaliteOnaylari_SandikId_Aktif). Geçerlilik uygulamadaki kuralla aynıdır:
-- sandık Kapandı (3) ya da Sevk Edildi (4) ve onaydaki kapanma tarihi sandığınkiyle aynı (ikisi de boşsa aynı sayılır).
-- Hiç madde kaydı olmayan sandıklar doldurulur.
INSERT INTO "SandikKaliteKontrolMaddeleri"
    ("SandikId", "MaddeTanimId", "MaddeBasligi", "KapanmaTarihi", "IsaretleyenKullaniciId", "IsaretTarihi", "CreatedDate", "CreatedBy")
SELECT o."SandikId", t."Id", t."Baslik", o."KapanmaTarihi", o."OnaylayanKullaniciId", o."OnayTarihi",
       now() AT TIME ZONE 'Europe/Istanbul', '20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql'
FROM "SandikKaliteOnaylari" o
JOIN "Sandiklar" s ON s."Id" = o."SandikId"
CROSS JOIN "KaliteKontrolMaddeTanimlari" t
WHERE t."AktifMi"
  AND o."KaldirmaTarihi" IS NULL
  AND s."DurumId" IN (3, 4)
  AND o."KapanmaTarihi" IS NOT DISTINCT FROM s."KapanmaTarihi"
  AND NOT EXISTS (SELECT 1 FROM "SandikKaliteKontrolMaddeleri" m WHERE m."SandikId" = o."SandikId")
ORDER BY o."SandikId", t."Sira", t."Id";

DO $$
DECLARE
    sandik_sayisi integer;
    madde_sayisi integer;
BEGIN
    SELECT count(DISTINCT "SandikId"), count(*) INTO sandik_sayisi, madde_sayisi
    FROM "SandikKaliteKontrolMaddeleri" WHERE "CreatedBy" = '20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql';
    RAISE NOTICE 'Geri doldurma: % sandıkta % kontrol maddesi (bu betikle yazılanların toplamı).', sandik_sayisi, madde_sayisi;
END $$;

DO $$
DECLARE
    satir record;
BEGIN
    FOR satir IN
        SELECT r."Ad" AS rol, tip."Deger" AS seviye
        FROM "RolYetkileri" ry
        JOIN "Roller" r ON r."Id" = ry."RolId"
        JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId" AND m."Kod" = 'sandik-kalite-maddeleri'
        JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        ORDER BY r."Id"
    LOOP
        RAISE NOTICE 'Rol "%": sandik-kalite-maddeleri = %', satir.rol, satir.seviye;
    END LOOP;
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261206_01_Sandik_Kalite_Kontrol_Maddeleri', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
