-- =====================================================================================
-- 44 · Grid Nakliye, Faz 5 (3 Aralık 2026): irsaliye Grid Sahası'ndan; sefer = irsaliye.
--
-- Sefer artık elle açılmaz: Grid Sahası'nda ürün seçilip irsaliye oluşturulunca, yola çıkmış (Yolda) ve irsaliye numaralı
-- olarak doğar. Mevcut irsaliyeye sonradan ek (30 gün) kalır.
-- 1) GridSeferleri: "IslemAnahtari" (uuid, boş olabilir; irsaliye oluşturma isteğinin tekrar anahtarı, benzersiz kısmi
--    indeks IX_GridSeferleri_IslemAnahtari, boşlar hariç) ve "IstekHash" (varchar(64); istek özeti). Kısıt
--    CK_GridSeferleri_IslemAnahtari: ikisi birlikte dolar.
-- 2) GridSevkKayitlari: "EklendigiRevizyonNo" (integer, boş olabilir): irsaliye kesiminde girenler 0, mevcut irsaliyeye
--    sonradan eklenenler eklendikleri revizyon. Var olan seferli ve "sonradan eklenmemiş" kayıtlar kesimde girmiştir: 0
--    yazılır (yalnız irsaliye numaralı seferlerde). Var olan sonradan eklenmiş kayıtlar BOŞ kalır (hangi revizyonda eklendiği
--    bilinmez, tahmin edilmez): "Rev. N ekleri" Excel'ine girmezler, "tüm kalemler" Excel'inde vardır. Kısıt
--    CK_GridSevkKayitlari_EklendigiRevizyonNo: değer varsa >= 0 ve kayıt bir sefere bağlı.
-- 3) GridIrsaliyeEkleri (yeni tablo): mevcut irsaliyeye her ekin tekrar anahtarı (uuid, benzersiz), istek özeti, sefer
--    (RESTRICT), ekle oluşan revizyon (> 0) ve ekleyen kullanıcı (yalnız iz, FK yok).
-- 4) CK_GridSeferleri_Irsaliye yeniden kurulur: numara ve tarih birlikte dolar; Yolda seferde numara her zaman vardır,
--    Yükleniyor seferde hiç yoktur; İptal seferde olabilir (etkin kaydı kalmayan yola çıkmış sefer iptal edilince verilmiş
--    numara silinmez).
-- 5) Geçiş (yalnız yerel/test veritabanı; canlıda Faz 2 alınmadığı için Yükleniyor sefer yoktur): etkin (Geri Alındı
--    olmayan) kaydı olan Yükleniyor sefer Yolda olur (çıkış = irsaliye tarihi = betik anı) ve 42 numaralı betiğin geri
--    doldurma kuralıyla irsaliye numarası alır; kaydı olmayan Yükleniyor sefer İptal olur (gerekçe "Faz 5 geçişi: manuel
--    sefer kaldırıldı"). Enum değeri 1 (Yükleniyor) sözleşmede kalır, yeni kayıt üretilmez.
--
-- Yıkıcı değildir, tekrar çalıştırılabilir: kolon/kısıt/indeks/tablo varsa eklenmez, dolu değer değiştirilmez, kısıt aynı
-- tanımla yeniden kurulur. 42 uygulanmamışsa (irsaliye kolonları yoksa) hiçbir şey değiştirmeden durur. Kolon ve kısıt
-- eklemek GridSeferleri ve GridSevkKayitlari'ni kısa süre kilitler (kilit 5 sn içinde alınamazsa betik durur, tekrar
-- çalıştırılır); Grid/3K iş tablolarına (CekiSatirlari, Projeler…) dokunmaz. İzin eklemez (yeni izin yok). Yeni API'den
-- önce uygulanır (yeni API kolonları ve tabloyu okur ve yazar; yoksa irsaliye komutları ve sefer ekranları hata verir,
-- Grid/3K kaydetmeleri bozulmaz). Eski (Faz 3) API ile birlikte çalıştırılmaz: Faz 3 API'nin manuel sefer açması
-- Yükleniyor sefer üretir. Finans/Ambalaj tablosuna dokunmaz.
-- =====================================================================================
BEGIN;
-- Kolon ve kısıt eklemek sefer ve kayıt tablolarını kısa süre kilitler; yoğun yazmada uzun beklemek yerine durur.
SET LOCAL lock_timeout = '5s';

DO $$
BEGIN
    IF to_regclass('"GridSeferleri"') IS NULL OR to_regclass('"GridSevkKayitlari"') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns
                      WHERE table_schema = 'public' AND table_name = 'GridSeferleri' AND column_name = 'IrsaliyeNo')
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns
                      WHERE table_schema = 'public' AND table_name = 'GridSevkKayitlari' AND column_name = 'IrsaliyeSonrasiEklendi') THEN
        RAISE EXCEPTION '42 numaralı betik (20261128_01_Grid_Irsaliye) uygulanmamış; önce o çalıştırılmalı. Betik durduruldu.';
    END IF;
END $$;

-- ===== Kolonlar =====
ALTER TABLE "GridSeferleri" ADD COLUMN IF NOT EXISTS "IslemAnahtari" uuid;
ALTER TABLE "GridSeferleri" ADD COLUMN IF NOT EXISTS "IstekHash" character varying(64);
ALTER TABLE "GridSevkKayitlari" ADD COLUMN IF NOT EXISTS "EklendigiRevizyonNo" integer;

-- ===== Yükleniyor sefer geçişi (kısıt geçiş süresince kaldırılır, sonunda yeni tanımla kurulur) =====
ALTER TABLE "GridSeferleri" DROP CONSTRAINT IF EXISTS "CK_GridSeferleri_Irsaliye";

-- Etkin kaydı olan Yükleniyor sefer yola çıkar (çıkış = betik anı).
UPDATE "GridSeferleri" s
SET "Durum" = 2,
    "CikisTarihi" = COALESCE(s."CikisTarihi", now() AT TIME ZONE 'Europe/Istanbul'),
    "UpdatedDate" = now() AT TIME ZONE 'Europe/Istanbul',
    "UpdatedBy" = '20261203_01_Grid_Irsaliye_Sahadan.sql'
WHERE s."Durum" = 1
  AND EXISTS (SELECT 1 FROM "GridSevkKayitlari" k WHERE k."GridSeferiId" = s."Id" AND k."Durum" <> 5);

-- Numarası boş Yolda seferler: 42 numaralı betikle aynı kural (çıkış tarihi sırasıyla, eşitlikte kimlik; çıkış yılının sırası).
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

-- Kaydı olmayan Yükleniyor sefer iptal edilir (manuel sefer kaldırıldı).
UPDATE "GridSeferleri"
SET "Durum" = 3,
    "IptalGerekcesi" = 'Faz 5 geçişi: manuel sefer kaldırıldı',
    "UpdatedDate" = now() AT TIME ZONE 'Europe/Istanbul',
    "UpdatedBy" = '20261203_01_Grid_Irsaliye_Sahadan.sql'
WHERE "Durum" = 1;

-- Kesimde girmiş (sonradan eklenmemiş) seferli kayıtlar revizyon 0; sonradan eklenenler boş kalır.
UPDATE "GridSevkKayitlari" k
SET "EklendigiRevizyonNo" = 0
WHERE k."EklendigiRevizyonNo" IS NULL AND NOT k."IrsaliyeSonrasiEklendi"
  AND EXISTS (SELECT 1 FROM "GridSeferleri" s WHERE s."Id" = k."GridSeferiId" AND s."IrsaliyeNo" IS NOT NULL);

-- ===== Kısıtlar ve indeksler =====
ALTER TABLE "GridSeferleri" ADD CONSTRAINT "CK_GridSeferleri_Irsaliye"
    CHECK (("IrsaliyeNo" IS NULL) = ("IrsaliyeTarihi" IS NULL) AND ("Durum" <> 2 OR "IrsaliyeNo" IS NOT NULL)
           AND ("Durum" <> 1 OR "IrsaliyeNo" IS NULL));
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_GridSeferleri_IslemAnahtari') THEN
        ALTER TABLE "GridSeferleri" ADD CONSTRAINT "CK_GridSeferleri_IslemAnahtari"
            CHECK (("IslemAnahtari" IS NULL) = ("IstekHash" IS NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_GridSevkKayitlari_EklendigiRevizyonNo') THEN
        ALTER TABLE "GridSevkKayitlari" ADD CONSTRAINT "CK_GridSevkKayitlari_EklendigiRevizyonNo"
            CHECK ("EklendigiRevizyonNo" IS NULL OR ("EklendigiRevizyonNo" >= 0 AND "GridSeferiId" IS NOT NULL));
    END IF;
END $$;
-- Aynı tekrar anahtarıyla ikinci irsaliye açılamaz (eşzamanlı tekrar ikinci sefer açmaz).
CREATE UNIQUE INDEX IF NOT EXISTS "IX_GridSeferleri_IslemAnahtari" ON "GridSeferleri" ("IslemAnahtari") WHERE "IslemAnahtari" IS NOT NULL;

-- ===== Mevcut irsaliyeye ek işlemleri =====
CREATE TABLE IF NOT EXISTS "GridIrsaliyeEkleri" (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY,
    "GridSeferiId" integer NOT NULL,
    "IslemAnahtari" uuid NOT NULL,
    "IstekHash" character varying(64) NOT NULL,
    "RevizyonNo" integer NOT NULL,
    "KullaniciId" integer,
    "CreatedDate" timestamp without time zone NOT NULL,
    "UpdatedDate" timestamp without time zone,
    "CreatedBy" text,
    "UpdatedBy" text,
    CONSTRAINT "PK_GridIrsaliyeEkleri" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_GridIrsaliyeEkleri_RevizyonNo" CHECK ("RevizyonNo" > 0),
    CONSTRAINT "FK_GridIrsaliyeEkleri_GridSeferleri_GridSeferiId" FOREIGN KEY ("GridSeferiId") REFERENCES "GridSeferleri" ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_GridIrsaliyeEkleri_IslemAnahtari" ON "GridIrsaliyeEkleri" ("IslemAnahtari");
CREATE INDEX IF NOT EXISTS "IX_GridIrsaliyeEkleri_GridSeferiId" ON "GridIrsaliyeEkleri" ("GridSeferiId");

DO $$
BEGIN
    RAISE NOTICE 'Yükleniyor sefer kalmadı: %', NOT EXISTS (SELECT 1 FROM "GridSeferleri" WHERE "Durum" = 1);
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
VALUES ('20261203_01_Grid_Irsaliye_Sahadan', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
