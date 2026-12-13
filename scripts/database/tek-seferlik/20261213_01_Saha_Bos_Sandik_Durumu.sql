-- =====================================================================================
-- İÇİNDE ÜRÜN OLAN 3 "BOŞ" SAHA SANDIĞINI "HAZIRLANIYOR" YAPMA (tek seferlik veri düzeltmesi, 13.12.2026)
--
-- Neden: Saha projesinin 1 numaralı sandığı, ürünleri başka sandığa taşındığı için Boş'a düşmüştü. Grid'in sonradan
--   gönderdiği kalem 3K'da "Tam Geldi" işaretlenince sandığa konulan adet (2) yazıldı ama sandık durumu güncellenmedi;
--   sandık dolu olduğu hâlde Boş kaldı (dashboard'da "Boş 3"). Kod düzeltmesi: UcKSandikIcerikSenkronizasyonHelper artık
--   ürün giren Boş sandığı Hazırlanıyor yapar. Bu betik düzeltmeden önce oluşmuş 3 kaydı aynı kurala getirir.
--   Kullanıcı kararı (13.12.2026): sandıklar Hazırlanıyor yapılır.
--
-- Hedefler (3K_Db_Canli, 13.12.2026 sorgusu; her biri Id + ProjeNo + SandikNo ile kilitli):
--   Sandık 4251  PA600-17-SAHA  No 1  (içerik 35678, konulan 2)
--   Sandık 4253  PA600-31-SAHA  No 1  (içerik 35729, konulan 2)
--   Sandık 4394  PA600-33-SAHA  No 1  (içerik 36868, konulan 2)
--
-- Yalnız "Sandiklar"."DurumId" (1 → 2), "UpdatedDate" ve "UpdatedBy" değişir. Başka tabloya yazılmaz (betik kaydı hariç).
--   Boş → Hazırlanıyor sandık açılma/kapanma olayı değildir (SandikDurumOlayKurali); kapanma tarihi zaten boştur.
--   "Sandiklar" güncelleme tetikleyicisi (Ambalaj kaynak kuyruğu) yalnız no/ad/tip/ölçü değişince çalışır; durum değişimi
--   kuyruğa satır yazmaz.
--
-- Durduran güvenlik kontrolleri (hiçbir şey değişmeden RAISE):
--   * Hedef Id başka bir projeye ya da sandık numarasına aitse (kimlik kilidi tutmuyorsa).
--   * Hedef sandık hâlâ Boş ama içinde konulan adedi 0'dan büyük içerik yoksa (veri 13.12'den sonra değişmiş).
--   Hedef sandık artık Boş değilse (betik çalışmış ya da sandık uygulamada işlem görmüş) ona dokunulmaz, NOTICE yazılır.
--
-- Bilgi: hedefler dışında içinde ürün olan Boş sandık varsa NOTICE olarak listelenir, onlara dokunulmaz.
--
-- ÇALIŞTIRMA (önce veritabanı yedeği alın; pgAdmin'de sorgu aracını 3K_Db düğümünden açın):
--   1) Önizleme: dosyayı olduğu gibi çalıştırın. Değişecek sandıklar NOTICE olarak yazılır ve betik "ÖNİZLEME" hatasıyla
--      durur; hiçbir şey değişmez.
--   2) Uygulama: aynı pencerede, dosyadan ÖNCE şu satırı çalıştırın (değer bağlı veritabanının adı olmalı):
--        SET uc_k.saha_bos_sandik_duzelt = '3K_Db';
--      Onay yoksa ya da başka bir veritabanına bağlıysanız betik hiçbir şey değiştirmeden durur.
--   psql -d 3K_Db -v ON_ERROR_STOP=1 -c "SET uc_k.saha_bos_sandik_duzelt = '3K_Db'" -f <bu dosya>
-- Tek transaction'dır; herhangi bir adımda hata olursa hiçbir değişiklik kalmaz. Tekrar çalıştırılabilir.
-- =====================================================================================
BEGIN;

SET LOCAL lock_timeout = '10s';

DO $$
DECLARE
    c_bos         constant integer := 1;
    c_hazirlaniyor constant integer := 2;
    c_betik       constant text := '20261213_01_Saha_Bos_Sandik_Durumu';
    v_onay        text := current_setting('uc_k.saha_bos_sandik_duzelt', true);
    v_duzeltilecek integer[] := '{}';
    v_n           integer;
    h             record;
    r             record;
BEGIN
    FOR h IN
        SELECT *
          FROM (VALUES (4251, 'PA600-17-SAHA', '1'),
                       (4253, 'PA600-31-SAHA', '1'),
                       (4394, 'PA600-33-SAHA', '1')) AS t(sandik_id, proje_no, sandik_no)
    LOOP
        SELECT s."Id", s."DurumId", s."SandikNo", p."ProjeNo",
               (SELECT count(*) FROM "SandikIcerikleri" i
                 WHERE i."SandikId" = s."Id" AND i."KonulanAdet" > 0) AS dolu_icerik
          INTO r
          FROM "Sandiklar" s
          JOIN "Projeler" p ON p."Id" = s."ProjeId"
         WHERE s."Id" = h.sandik_id
           FOR UPDATE OF s;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Sandık % bulunamadı (beklenen % / No %). Hiçbir şey değişmedi.',
                h.sandik_id, h.proje_no, h.sandik_no;
        END IF;
        IF r."ProjeNo" IS DISTINCT FROM h.proje_no OR r."SandikNo" IS DISTINCT FROM h.sandik_no THEN
            RAISE EXCEPTION 'Sandık % beklenen kayıt değil: % / No % bulundu, % / No % bekleniyordu. Hiçbir şey değişmedi.',
                h.sandik_id, r."ProjeNo", r."SandikNo", h.proje_no, h.sandik_no;
        END IF;

        IF r."DurumId" <> c_bos THEN
            RAISE NOTICE 'Atlandı: sandık % (% / No %) artık Boş değil (durum %); dokunulmaz.',
                h.sandik_id, h.proje_no, h.sandik_no, r."DurumId";
            CONTINUE;
        END IF;
        IF r.dolu_icerik = 0 THEN
            RAISE EXCEPTION 'Sandık % (% / No %) Boş ve içinde konulan ürün yok; veri 13.12.2026''dan sonra değişmiş, yeniden incelenmeli. Hiçbir şey değişmedi.',
                h.sandik_id, h.proje_no, h.sandik_no;
        END IF;

        RAISE NOTICE 'Düzeltilecek: sandık % (% / No %), konulan ürünlü içerik %: Boş → Hazırlanıyor.',
            h.sandik_id, h.proje_no, h.sandik_no, r.dolu_icerik;
        v_duzeltilecek := v_duzeltilecek || h.sandik_id;
    END LOOP;

    FOR r IN
        SELECT s."Id", p."ProjeNo", s."SandikNo"
          FROM "Sandiklar" s
          JOIN "Projeler" p ON p."Id" = s."ProjeId"
         WHERE s."DurumId" = c_bos
           AND s."Id" NOT IN (4251, 4253, 4394)
           AND EXISTS (SELECT 1 FROM "SandikIcerikleri" i WHERE i."SandikId" = s."Id" AND i."KonulanAdet" > 0)
         ORDER BY p."ProjeNo", s."SandikNo"
    LOOP
        RAISE NOTICE 'Bilgi (dokunulmaz): içinde ürün olan Boş sandık % (% / No %).', r."Id", r."ProjeNo", r."SandikNo";
    END LOOP;

    IF v_onay IS DISTINCT FROM current_database() THEN
        RAISE EXCEPTION 'ÖNİZLEME: % sandık düzeltilecek. Uygulamak için aynı oturumda önce SET uc_k.saha_bos_sandik_duzelt = ''%''; verin. Hiçbir şey değişmedi.',
            coalesce(array_length(v_duzeltilecek, 1), 0), current_database();
    END IF;

    UPDATE "Sandiklar"
       SET "DurumId"     = c_hazirlaniyor,
           "UpdatedDate" = now() AT TIME ZONE 'Europe/Istanbul',
           "UpdatedBy"   = c_betik
     WHERE "Id" = ANY (v_duzeltilecek)
       AND "DurumId" = c_bos;
    GET DIAGNOSTICS v_n = ROW_COUNT;

    IF v_n <> coalesce(array_length(v_duzeltilecek, 1), 0) THEN
        RAISE EXCEPTION 'Doğrulama: % sandık bekleniyordu, % güncellendi. Geri alındı.',
            coalesce(array_length(v_duzeltilecek, 1), 0), v_n;
    END IF;
    RAISE NOTICE 'Tamam: % sandık Hazırlanıyor yapıldı.', v_n;
END
$$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261213_01_Saha_Bos_Sandik_Durumu', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
