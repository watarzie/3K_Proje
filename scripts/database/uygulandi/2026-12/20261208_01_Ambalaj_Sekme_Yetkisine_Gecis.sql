-- =====================================================================================
-- 51 · AMBALAJ YETKİSİNİN SEKME DÜZEYİNE İNDİRİLMESİ (8 Aralık 2026)
--
-- Yeni model (Finans'taki gibi): Ambalaj Üretim Listesi (ambalaj-uretim-listesi, Id 46) altında yalnız beş rotasız
-- düğüm kalır:
--   5281 ambalaj-sekme-uretim       (MENU.AMBALAJ_SEKME_URETIM)       Üretim: proje listesi, plan, form, yaşam döngüsü
--   5282 ambalaj-sekme-ozel-sandik  (MENU.AMBALAJ_SEKME_OZEL_SANDIK)  Özel Sandıklar: liste, kayıt, finansa aktarım
--   5283 ambalaj-sekme-ic-sandik    (MENU.AMBALAJ_SEKME_IC_SANDIK)    İç Sandık Tipleri: liste ve tanım işlemleri
--   5284 ambalaj-sekme-raporlar     (MENU.AMBALAJ_SEKME_RAPORLAR)     Raporlar: rapor, gerçekleşen, m³, PDF/Excel
--   5285 ambalaj-kritik-islem       (MENU.AMBALAJ_KRITIK_ISLEM)       Kritik işlem (W): iptal, durumu geri alma, yeniden
--                                                                     açma, kritik veri, form sonrası seçim, tamamlanan
--                                                                     projeye ekleme
-- Sekmenin R izni sekmedeki bütün verileri (ölçü, m³, sarf, kaynak, bütün üretim durumları) gösterir; W izni sekmedeki
-- bütün işlemleri yapar. Alan maskesi, durum görünürlüğü ve işlem izinleri (ambalaj-kayit-duzenle, ambalaj-m3-goruntule,
-- ambalaj-bekleyen-goruntule …, 34 kod) kaldırılır. Gerekçe, kritik işlem kaydı ve kayda bağlı kapılar (ilk form,
-- PO/finans engeli) uygulamada aynen kalır.
--
-- ADIMLAR (tek transaction):
--   1) Beş düğüm 46'nın altına eklenir (varsa eklenmez). Eklendiği çalıştırmada Admin (Id 1) W alır.
--   2) Hiçbir rolün bugün yapabildiği iş azalmasın diye silinecek kodların seviyesi eşlendiği düğüme taşınır:
--      yeni seviye = en yüksek(mevcut düğüm seviyesi, eşlenen eski kodların seviyesi), rolün 46 seviyesini aşmadan
--      (Admin her düğümde W). Eşleme kuralları (README'de "51" satırı):
--        · Görüntüleme kodları (…-goruntule, ambalaj-form-indir ve kök) en fazla R taşır: görüntüleme kodundaki W,
--          sekme W'sine (işleme) dönüşmez.
--        · İşlem kodları yalnız W ise ve rolün 46 seviyesi W ise taşınır: işlem kodundaki R bugün hiçbir şey
--          açmıyordu, görüntüleme vermez; kök R iken işlem W'si de eski modelde hiçbir işlem açmıyordu (kök tavandı),
--          bu yüzden sekmeye R olarak da katkı vermez. Böylece yalnız işlem kodu taşıyan kritik düğüme (5285) R yazılmaz.
--        · ambalaj-excel-indir ve ambalaj-pdf-indir tek başına seviye vermez (yeni modelde sekmenin R'sidir).
--        · İç Sandık Tipleri listesi bugün yalnız kök R ile açıldığından kökte R/W olan rol bu sekmede R alır.
--      NOT: sekme W'si olan rol sekmenin bütün işlemlerini yapar (ör. yalnız "kayıt ekle" W'si olan rol artık planı da
--      kaydeder). Seviyesi değişen her rol × düğüm NOTICE olarak yazılır.
--   3) 46 altında kalan bütün diğer kodlar (beş yeni düğüm hariç) RolYetkileri kayıtlarıyla birlikte SİLİNİR. Silinecek
--      kodlar ve rol × seviye kararları önce NOTICE olarak listelenir.
--
-- GÜVENLİK: 3. adım yıkıcıdır. Onay, işlemin yapılacağı veritabanının adıdır; betik yalnız bağlı olduğu veritabanının
--   adı onayla aynıysa çalışır, aksi hâlde listeyi yazıp HİÇBİR ŞEY DEĞİŞTİRMEDEN durur (bütün adımlar geri alınır).
--   Önce onaysız çalıştırıp listeyi görün, sonra:
--   psql -d 3K_Db ... -v ON_ERROR_STOP=1 -c "SET uc_k.ambalaj_sekme_yetkisi = '3K_Db'" -f <bu dosya>
--   (pgAdmin: sorgu aracını 3K_Db veritabanından açın; aynı pencerede önce SET satırını, sonra bu dosyayı çalıştırın.)
-- Tekrar çalıştırılabilir: silinecek kod kalmadıysa onay istemez ve hiçbir izni değiştirmez (yöneticinin sonradan
--   düşürdüğü sekme izni, Admin'inki dahil, geri yükseltilmez); düğümler varsa eklenmez. 46 yoksa, R/W yetki tipleri
--   yoksa ya da 5281–5285 kimliklerinden veya kodlardan biri başka bir menü tanımına aitse hiçbir şey değiştirmeden durur.
-- Yalnız MenuTanimlari ve RolYetkileri'ne dokunur; Ambalaj, Finans ve Grid/3K iş tablolarına dokunmaz.
-- YEDEK: bu betikten ÖNCE geri-alma/20261208_01_Ambalaj_Sekme_Yedek.sql çalıştırılır; geri alma (eski API'ye dönüş)
--   geri-alma/20261208_01_Ambalaj_Sekme_Geri_Al.sql ile yapılır.
-- 50'den sonra, yeni API'den ÖNCE uygulanır: yeni API yalnız sekme kodlarını ister, betik yoksa bütün Ambalaj uçları
--   403 döner. Eski API betikten sonra çalışırsa silinen kodları istediği için Ambalaj uçları 403 döner; ikisi aynı
--   dağıtımda alınır.
-- =====================================================================================
BEGIN;

CREATE TEMP TABLE ambalaj_yeni_dugumler (
    id integer PRIMARY KEY, kod text NOT NULL UNIQUE, label_key text NOT NULL, icon text NOT NULL, sira integer NOT NULL
) ON COMMIT DROP;
INSERT INTO ambalaj_yeni_dugumler VALUES
    (5281, 'ambalaj-sekme-uretim',      'MENU.AMBALAJ_SEKME_URETIM',      'ri-hammer-line',          1),
    (5282, 'ambalaj-sekme-ozel-sandik', 'MENU.AMBALAJ_SEKME_OZEL_SANDIK', 'ri-archive-line',         2),
    (5283, 'ambalaj-sekme-ic-sandik',   'MENU.AMBALAJ_SEKME_IC_SANDIK',   'ri-inbox-archive-line',   3),
    (5284, 'ambalaj-sekme-raporlar',    'MENU.AMBALAJ_SEKME_RAPORLAR',    'ri-file-chart-line',      4),
    (5285, 'ambalaj-kritik-islem',      'MENU.AMBALAJ_KRITIK_ISLEM',      'ri-error-warning-line',   5);

-- Eski kod → yeni düğüm eşlemesi. tur: 'gorunum' en fazla R taşır, 'islem' yalnız kendisi ve rolün kökü W ise (W olarak)
-- taşınır.
-- Listede olmayan eski kod (ambalaj-excel-indir, ambalaj-pdf-indir) hiçbir düğüme taşınmaz.
CREATE TEMP TABLE ambalaj_kod_eslemesi (
    kod text NOT NULL, hedef_kod text NOT NULL, tur text NOT NULL CHECK (tur IN ('gorunum', 'islem')),
    PRIMARY KEY (kod, hedef_kod)
) ON COMMIT DROP;
INSERT INTO ambalaj_kod_eslemesi VALUES
    -- Üretim
    ('ambalaj-plan-goruntule',             'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-proje-detay-goruntule',      'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-sandik-listesi-goruntule',   'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-form-goruntule',             'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-form-indir',                 'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-bekleyen-goruntule',         'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-uretimde-goruntule',         'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-tamamlanan-goruntule',       'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-m3-goruntule',               'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-sarf-goruntule',             'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-kaynak-goruntule',           'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-olcu-goruntule',             'ambalaj-sekme-uretim', 'gorunum'),
    ('ambalaj-kayit-ekle',                 'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-kayit-duzenle',              'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-kayit-sil',                  'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-plan-olustur',               'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-dahil-et',                   'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-haric-tut',                  'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-durum-duzenle',              'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-uretimi-tamamla',            'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-form-olustur',               'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-form-yeniden-olustur',       'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-kaynak-mudahalesi',          'ambalaj-sekme-uretim', 'islem'),
    ('ambalaj-gerceklesme-duzelt',         'ambalaj-sekme-uretim', 'islem'),
    -- Özel Sandıklar (liste bugün kök R + durum görünürlüğüyle açılıyordu; kayıt ve finansa aktarım kayıt/durum izniyle)
    ('ambalaj-bekleyen-goruntule',         'ambalaj-sekme-ozel-sandik', 'gorunum'),
    ('ambalaj-uretimde-goruntule',         'ambalaj-sekme-ozel-sandik', 'gorunum'),
    ('ambalaj-tamamlanan-goruntule',       'ambalaj-sekme-ozel-sandik', 'gorunum'),
    ('ambalaj-kayit-ekle',                 'ambalaj-sekme-ozel-sandik', 'islem'),
    ('ambalaj-kayit-duzenle',              'ambalaj-sekme-ozel-sandik', 'islem'),
    ('ambalaj-kayit-sil',                  'ambalaj-sekme-ozel-sandik', 'islem'),
    ('ambalaj-durum-duzenle',              'ambalaj-sekme-ozel-sandik', 'islem'),
    -- İç Sandık Tipleri (liste bugün yalnız kök R ile açılıyordu; ekleme/güncelleme/durum kayıt düzenle, silme kayıt sil)
    ('ambalaj-uretim-listesi',             'ambalaj-sekme-ic-sandik', 'gorunum'),
    ('ambalaj-kayit-duzenle',              'ambalaj-sekme-ic-sandik', 'islem'),
    ('ambalaj-kayit-sil',                  'ambalaj-sekme-ic-sandik', 'islem'),
    -- Raporlar
    ('ambalaj-rapor-goruntule',            'ambalaj-sekme-raporlar', 'gorunum'),
    ('ambalaj-m3-rapor-goruntule',         'ambalaj-sekme-raporlar', 'gorunum'),
    -- Kritik işlem
    ('ambalaj-iptal',                      'ambalaj-kritik-islem', 'islem'),
    ('ambalaj-durumu-geri-al',             'ambalaj-kritik-islem', 'islem'),
    ('ambalaj-uretimi-yeniden-ac',         'ambalaj-kritik-islem', 'islem'),
    ('ambalaj-kritik-veri-duzenle',        'ambalaj-kritik-islem', 'islem'),
    ('ambalaj-form-sonrasi-secim-degistir', 'ambalaj-kritik-islem', 'islem'),
    ('ambalaj-tamamlanan-projeye-ekle',    'ambalaj-kritik-islem', 'islem');

-- 1) Ön koşullar, çakışma denetimi ve düğümler.
DO $$
DECLARE
    kok_id integer;
    cakisan text;
    satir record;
BEGIN
    RAISE NOTICE 'Veritabanı: %', current_database();
    SELECT "Id" INTO kok_id FROM "MenuTanimlari" WHERE "Kod" = 'ambalaj-uretim-listesi';
    IF kok_id IS NULL THEN
        RAISE EXCEPTION 'ambalaj-uretim-listesi menü kökü bulunamadı; betik durduruldu.';
    END IF;
    IF (SELECT count(*) FROM "LookupYetkiTipleri" WHERE "Deger" IN ('R', 'W')) <> 2 THEN
        RAISE EXCEPTION 'R/W yetki tipleri bulunamadı; betik durduruldu.';
    END IF;
    SELECT string_agg(format('%s (%s)', m."Id", m."Kod"), ', ' ORDER BY m."Id") INTO cakisan
    FROM "MenuTanimlari" m
    JOIN ambalaj_yeni_dugumler d ON d.id = m."Id" OR d.kod = m."Kod"
    WHERE m."Id" <> d.id OR m."Kod" <> d.kod OR m."ParentId" IS DISTINCT FROM kok_id;
    IF cakisan IS NOT NULL THEN
        RAISE EXCEPTION '5281–5285 kimliklerinden veya Ambalaj sekme kodlarından biri başka bir menü tanımına ait: %; betik durduruldu.', cakisan;
    END IF;

    FOR satir IN
        SELECT d.* FROM ambalaj_yeni_dugumler d
        WHERE NOT EXISTS (SELECT 1 FROM "MenuTanimlari" m WHERE m."Id" = d.id)
        ORDER BY d.id
    LOOP
        INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Route", "Sira", "ParentId", "CreatedDate", "CreatedBy")
        VALUES (satir.id, satir.kod, satir.label_key, satir.icon, NULL, satir.sira, kok_id,
                now() AT TIME ZONE 'Europe/Istanbul', '20261208_01_Ambalaj_Sekme_Yetkisine_Gecis.sql');
        -- Yalnız düğümü eklediği çalıştırmada Admin W alır; sonradan değiştirilen Admin izni geri yükseltilmez.
        INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
        SELECT 1, satir.id, (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = 'W'),
               now() AT TIME ZONE 'Europe/Istanbul', '20261208_01_Ambalaj_Sekme_Yetkisine_Gecis.sql'
        WHERE EXISTS (SELECT 1 FROM "Roller" WHERE "Id" = 1)
          AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" ry WHERE ry."RolId" = 1 AND ry."MenuTanimiId" = satir.id);
        RAISE NOTICE 'Düğüm eklendi: % (%), Admin W', satir.kod, satir.id;
    END LOOP;
    PERFORM setval(pg_get_serial_sequence('"MenuTanimlari"', 'Id'), (SELECT max("Id") FROM "MenuTanimlari"));
END $$;

-- Silinecek kodlar: ambalaj-uretim-listesi ağacında kök ve beş yeni düğüm dışındaki her şey.
CREATE TEMP TABLE ambalaj_silinecek ON COMMIT DROP AS
WITH RECURSIVE agac AS (
    SELECT m."Id", m."Kod", 0 AS derinlik FROM "MenuTanimlari" m WHERE m."Kod" = 'ambalaj-uretim-listesi'
    UNION ALL
    SELECT c."Id", c."Kod", a.derinlik + 1 FROM "MenuTanimlari" c JOIN agac a ON c."ParentId" = a."Id"
)
SELECT a."Id" AS id, a."Kod" AS kod, a.derinlik
FROM agac a
WHERE a.derinlik > 0
  AND a."Kod" NOT IN (SELECT kod FROM ambalaj_yeni_dugumler);

-- 2) Eski kod seviyelerini yeni düğümlere taşı (silmeden önce). Seviye: N=1 < R=2 < W=3. Silinecek kod yoksa geçiş
--    tamamlanmıştır; hiçbir seviye değişmez.
CREATE TEMP TABLE ambalaj_sekme_hedef ON COMMIT DROP AS
WITH seviyeler AS (
    SELECT ry."RolId" AS rol_id, m."Kod" AS kod,
           CASE tip."Deger" WHEN 'W' THEN 3 WHEN 'R' THEN 2 ELSE 1 END AS seviye
    FROM "RolYetkileri" ry
    JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId"
    JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
),
kok AS (SELECT rol_id, seviye FROM seviyeler WHERE kod = 'ambalaj-uretim-listesi'),
-- İşlem kodundaki W yalnız kök W iken bir işi açıyordu; kök R iken katkısı yoktur (LEAST ile R'ye düşürülüp sekme
-- R'si olarak taşınmaz).
eski AS (
    SELECT e.hedef_kod, s.rol_id,
           max(CASE WHEN e.tur = 'gorunum' THEN LEAST(s.seviye, 2)
                    WHEN s.seviye = 3 AND k.seviye = 3 THEN 3
                    ELSE 1 END) AS seviye
    FROM ambalaj_kod_eslemesi e
    JOIN seviyeler s ON s.kod = e.kod
    JOIN kok k ON k.rol_id = s.rol_id
    WHERE e.kod IN (SELECT kod FROM ambalaj_silinecek) OR e.kod = 'ambalaj-uretim-listesi'
    GROUP BY e.hedef_kod, s.rol_id
),
mevcut AS (SELECT rol_id, kod AS hedef_kod, seviye FROM seviyeler WHERE kod IN (SELECT kod FROM ambalaj_yeni_dugumler))
SELECT k.rol_id, d.kod AS hedef_kod, d.sira, coalesce(mv.seviye, 1) AS eski,
       CASE WHEN k.rol_id = 1 THEN 3
            ELSE GREATEST(coalesce(mv.seviye, 1), LEAST(coalesce(e.seviye, 1), k.seviye)) END AS yeni
FROM kok k
CROSS JOIN ambalaj_yeni_dugumler d
LEFT JOIN eski e ON e.rol_id = k.rol_id AND e.hedef_kod = d.kod
LEFT JOIN mevcut mv ON mv.rol_id = k.rol_id AND mv.hedef_kod = d.kod
WHERE EXISTS (SELECT 1 FROM ambalaj_silinecek);

DO $$
DECLARE
    satir record;
BEGIN
    FOR satir IN
        SELECT r."Ad" AS rol, h.hedef_kod, h.eski, h.yeni
        FROM ambalaj_sekme_hedef h JOIN "Roller" r ON r."Id" = h.rol_id
        WHERE h.yeni > h.eski
        ORDER BY r."Id", h.sira
    LOOP
        RAISE NOTICE 'Rol "%": % % -> %', satir.rol, satir.hedef_kod,
            CASE satir.eski WHEN 3 THEN 'W' WHEN 2 THEN 'R' ELSE 'N' END,
            CASE satir.yeni WHEN 3 THEN 'W' WHEN 2 THEN 'R' ELSE 'N' END;
    END LOOP;
END $$;

UPDATE "RolYetkileri" ry
SET "YetkiTipiId" = (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = CASE h.yeni WHEN 3 THEN 'W' ELSE 'R' END),
    "UpdatedDate" = now() AT TIME ZONE 'Europe/Istanbul',
    "UpdatedBy" = '20261208_01_Ambalaj_Sekme_Yetkisine_Gecis.sql'
FROM ambalaj_sekme_hedef h
JOIN "MenuTanimlari" m ON m."Kod" = h.hedef_kod
WHERE ry."RolId" = h.rol_id AND ry."MenuTanimiId" = m."Id" AND h.yeni > h.eski AND h.yeni >= 2;

INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate", "CreatedBy")
SELECT h.rol_id, m."Id", (SELECT "Id" FROM "LookupYetkiTipleri" WHERE "Deger" = CASE h.yeni WHEN 3 THEN 'W' ELSE 'R' END),
       now() AT TIME ZONE 'Europe/Istanbul', '20261208_01_Ambalaj_Sekme_Yetkisine_Gecis.sql'
FROM ambalaj_sekme_hedef h
JOIN "MenuTanimlari" m ON m."Kod" = h.hedef_kod
WHERE h.yeni >= 2
  AND NOT EXISTS (SELECT 1 FROM "RolYetkileri" ry WHERE ry."RolId" = h.rol_id AND ry."MenuTanimiId" = m."Id");

-- 3) Eski kodları sil (onaylı).
DO $$
DECLARE
    onay text := current_setting('uc_k.ambalaj_sekme_yetkisi', true);
    satir record;
    adet integer;
BEGIN
    SELECT count(*) INTO adet FROM ambalaj_silinecek;
    IF adet = 0 THEN
        RAISE NOTICE 'Silinecek Ambalaj kodu yok; sekme yetkisine geçiş zaten tamamlanmış.';
        RETURN;
    END IF;
    FOR satir IN
        SELECT s.kod, coalesce(string_agg(format('%s=%s', r."Ad", tip."Deger"), ', ' ORDER BY r."Id"), '(rol kaydı yok)') AS roller
        FROM ambalaj_silinecek s
        LEFT JOIN "RolYetkileri" ry ON ry."MenuTanimiId" = s.id
        LEFT JOIN "Roller" r ON r."Id" = ry."RolId"
        LEFT JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
        GROUP BY s.kod
        ORDER BY s.kod
    LOOP
        RAISE NOTICE 'Silinecek: % · %', satir.kod, satir.roller;
    END LOOP;
    RAISE NOTICE 'Silinecek Ambalaj kodu: %', adet;

    IF onay IS DISTINCT FROM current_database() THEN
        RAISE EXCEPTION 'Onay yok veya bağlı veritabanıyla eşleşmiyor (bağlı veritabanı: "%", onay: "%"). Yukarıdaki % Ambalaj kodu rol izinleriyle silinecek; listeyi kontrol edip önce SET uc_k.ambalaj_sekme_yetkisi = ''<veritabanı adı>''; çalıştırın.',
            current_database(), coalesce(onay, ''), adet;
    END IF;

    DELETE FROM "RolYetkileri" WHERE "MenuTanimiId" IN (SELECT id FROM ambalaj_silinecek);
    -- Çocuklar önce: derinliği büyük olandan küçüğe.
    FOR satir IN SELECT id FROM ambalaj_silinecek ORDER BY derinlik DESC, id LOOP
        DELETE FROM "MenuTanimlari" WHERE "Id" = satir.id;
    END LOOP;
    RAISE NOTICE '% Ambalaj kodu ve rol izinleri silindi.', adet;
END $$;

-- Döküm: rol × Ambalaj kökü ve sekme seviyeleri.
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
        WHERE m."Kod" = 'ambalaj-uretim-listesi' OR m."Kod" IN (SELECT kod FROM ambalaj_yeni_dugumler)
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
VALUES ('20261208_01_Ambalaj_Sekme_Yetkisine_Gecis', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
