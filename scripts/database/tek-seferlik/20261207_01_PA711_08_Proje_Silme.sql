-- =====================================================================================
-- PA711-08 PROJESİNİ BÜTÜN KIRILIMLARIYLA SİLME (tek seferlik veri düzeltmesi, 07.12.2026)
--
-- Neden: PA711-08 çekisi canlıya yanlış yüklendi; sandıklar ve Ambalaj kayıtları oluştu, Ambalaj kayıtları Finans'a
--   aktarıldı, Finans'ta iptal edildi, üstüne iki çeki revizyonu uygulandı. Proje baştan yüklenecek. Kullanıcı kararı
--   (07.12.2026): proje kaydı dahil her şey silinir, denetim izleri de silinir, silinen her satır önce yedek tabloya yazılır.
--
-- Hedef proje çift kilitlidir: "Projeler"."Id" = 470 VE "ProjeNo" = 'PA711-08'. İkisi birlikte tutmazsa betik durur.
--   Id 470 yoksa (betik daha önce çalışmış) hiçbir şey yapmaz; PA711-08 başka bir kimlikle yeniden yüklenmişse ona dokunmaz.
--
-- Silinenler (3K_Db_Canli, 07.12.2026 sayımı):
--   Projeler 1, Cekiler 3 (ana 573, revizyon 584 ve 585), CekiSatirlari 421, CekiRevizyonTalepleri 2, Sandiklar 31,
--   SandikIcerikleri 421, HareketGecmisleri 544, ProjeFotografBaglantilari 1, OnayBekleyenIslemler 2 (çeki revizyonu
--   onayları), Bildirimler 3, KullaniciBildirimleri 33, AmbalajUretimKayitlari 32, AmbalajUretimHareketleri 1501,
--   AmbalajUretimFormuKayitlari 25, AmbalajUretimFormuSurumleri 1, AmbalajKaynakSenkronizasyonKuyrugu 1,
--   FinansIsKayitlari 50 (hepsi İptal Edildi, kaynak pasif), FinansDegisiklikGecmisleri 250.
--   Denetim tabloları (hareket, bildirim, Finans değişiklik geçmişi) çalıştırma anına kadar artmış olabilir; betik
--   o anki sayıyı siler ve önizlemede yazar.
--
-- Durduran güvenlik kontrolleri (hiçbir şey değişmeden RAISE):
--   * Çekirdek sayılar 07.12 sayımından farklıysa (çeki 3, çeki satırı 421, sandık 31, sandık içeriği 421, revizyon
--     talebi 2, Ambalaj kaydı 32, Finans iş kaydı 50): proje o tarihten sonra değişmiş, envanter yeniden alınmalı.
--   * Sandığa konan ürün, sevkiyat, saha aktarımı/taşıması, proje transferi, stok hareketi, yükleme planı/oturumu varsa.
--   * Finans iş kaydı iptal dışı bir durumdaysa ya da kaynağı aktifse; sipariş kalemi, PO onay talebi, belge, gider veya
--     düzenli iş bağı varsa (ödeme/fatura zinciri bu betikle silinmez).
--   * Ambalaj kaydı Tamamlandı, üretime alınmış ya da finans tarihi dolu ise.
--   * Silinecek satırlara bu listede olmayan herhangi bir tablodan yabancı anahtarla işaret eden satır varsa (sonradan
--     eklenen tablolar dahil; pg_constraint'ten okunur). Böylece CASCADE/SET NULL başka bir kaydı sessizce değiştiremez.
--
-- Sonda doğrulama: silinen her tablonun satır sayısı önizlemedekiyle aynı olmalı; şemadaki BÜTÜN tabloların satır sayısı
--   "önce − silinen" olmalı (başka hiçbir tabloda satır değişmemeli); hiçbir "...ProjeId" kolonunda 470 kalmamalı.
--   Uyuşmazlıkta RAISE ile transaction geri alınır.
--
-- Tetikleyici: "Sandiklar" silinince TR_AmbalajKaynak_Sandik_Delete, 470 için Ambalaj kaynak kuyruğuna satır yazar;
--   betik o satırı en sonda siler. COMMIT'te giden pg_notify Ambalaj işçisine boş kuyruk bulur.
--
-- Yedek: silinen her satır "_Yedek_20261207_01_PA711_08" tablosuna (Tablo, KayitId, Satir jsonb) aynı transaction içinde
--   yazılır. Doğrulamadan ve yeniden yüklemeden sonra elle silinebilir:  DROP TABLE "_Yedek_20261207_01_PA711_08";
--
-- Diskteki çeki dosyaları silinmez (sunucuda Uploads/470/ klasörü); elle arşive taşınır.
--
-- ÇALIŞTIRMA (önce veritabanı yedeği alın; API'yi durdurun ya da kimsenin çalışmadığı bir saatte verin):
--   1) Önizleme: dosyayı olduğu gibi çalıştırın. Silinecek sayılar NOTICE olarak yazılır ve betik "ÖNİZLEME" hatasıyla
--      durur; hiçbir şey değişmez.
--   2) Silme: aynı pencerede, dosyadan ÖNCE şu satırı çalıştırın (değer bağlı veritabanının adı olmalı):
--        SET uc_k.pa711_08_sil = '3K_Db';
--      Onay yoksa ya da başka bir veritabanına bağlıysanız betik hiçbir şey değiştirmeden durur.
--   psql -d 3K_Db -v ON_ERROR_STOP=1 -c "SET uc_k.pa711_08_sil = '3K_Db'" -f <bu dosya>
-- Tek transaction'dır; herhangi bir adımda hata olursa hiçbir değişiklik kalmaz. Tekrar çalıştırılabilir.
-- =====================================================================================
BEGIN;

SET LOCAL lock_timeout = '10s';

DO $$
DECLARE
    c_proje_id   constant integer := 470;
    c_proje_no   constant text    := 'PA711-08';
    v_onay       text := current_setting('uc_k.pa711_08_sil', true);
    v_proje_no   text;
    v_n          bigint;
    v_eklenen    bigint;
    v_hatalar    text := '';
    v_pk         text;
    v_kolon      text;
    r            record;
    -- Silme sırası: önce işaret edenler, sonra işaret edilenler (FK RESTRICT'ler buna göre).
    c_sira constant text[] := ARRAY[
        'KullaniciBildirimleri', 'Bildirimler', 'OnayBekleyenIslemler',
        'FinansDegisiklikGecmisleri', 'FinansKaynakBastirmalari', 'FinansIsKayitlari',
        'AmbalajUretimHareketleri', 'AmbalajUretimFormuKayitlari', 'AmbalajUretimGerceklesmeleri',
        'AmbalajUretimFormuSurumleri', 'AmbalajUretimKayitlari',
        'HareketGecmisleri', 'HareketGecmisleriArsiv',
        'SandikDurumOlaylari', 'SandikDuzeltmeKayitlari', 'SandikTopluTasimaIslemleri', 'SandikUrunTransferleri',
        'SandikIcerikleri', 'CekiRevizyonTalepleri', 'Sandiklar', 'CekiSatirlari', 'Cekiler',
        'ProjeFotografBaglantilari', 'Projeler', 'AmbalajKaynakSenkronizasyonKuyrugu'];
    -- 07.12.2026 canlı kopya sayımı: çekirdek kırılımlar bundan farklıysa proje sonradan değişmiştir.
    c_beklenen constant jsonb := '{"Cekiler": 3, "CekiSatirlari": 421, "Sandiklar": 31, "SandikIcerikleri": 421,
        "CekiRevizyonTalepleri": 2, "AmbalajUretimKayitlari": 32, "FinansIsKayitlari": 50}';
BEGIN
    RAISE NOTICE 'Bağlı veritabanı: %', current_database();

    -- 1) Çift kilit: kimlik ve proje no birlikte.
    SELECT "ProjeNo" INTO v_proje_no FROM "Projeler" WHERE "Id" = c_proje_id FOR UPDATE;
    IF NOT FOUND THEN
        SELECT count(*) INTO v_n FROM "Projeler" WHERE "ProjeNo" = c_proje_no;
        RAISE NOTICE 'Proje Id % yok: betik daha önce çalışmış. % kimliği farklı % proje var (yeniden yüklenmiş olabilir); bu betik ona dokunmaz. Hiçbir şey değişmedi.',
            c_proje_id, c_proje_no, v_n;
        RETURN;
    END IF;
    IF v_proje_no IS DISTINCT FROM c_proje_no THEN
        RAISE EXCEPTION 'Proje Id % beklenen % değil, "%". Hiçbir şey değişmedi.', c_proje_id, c_proje_no, v_proje_no;
    END IF;

    -- 2) Silinecek satırların kimlikleri (her tablonun birincil anahtarıyla).
    CREATE TEMP TABLE pa711_sil (tablo text NOT NULL, id bigint NOT NULL, PRIMARY KEY (tablo, id)) ON COMMIT DROP;

    INSERT INTO pa711_sil SELECT 'Projeler', c_proje_id;
    INSERT INTO pa711_sil SELECT 'Cekiler', "Id" FROM "Cekiler" WHERE "ProjeId" = c_proje_id;
    INSERT INTO pa711_sil SELECT 'CekiSatirlari', "Id" FROM "CekiSatirlari"
     WHERE "CekiId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Cekiler');
    INSERT INTO pa711_sil SELECT 'Sandiklar', "Id" FROM "Sandiklar" WHERE "ProjeId" = c_proje_id;
    INSERT INTO pa711_sil SELECT 'SandikIcerikleri', "Id" FROM "SandikIcerikleri"
     WHERE "SandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar')
        OR "CekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari');
    INSERT INTO pa711_sil SELECT 'CekiRevizyonTalepleri', "Id" FROM "CekiRevizyonTalepleri"
     WHERE "ProjeId" = c_proje_id
        OR "AnaCekiId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Cekiler')
        OR "UygulananRevizyonCekiId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Cekiler');
    INSERT INTO pa711_sil SELECT 'SandikDurumOlaylari', "Id" FROM "SandikDurumOlaylari"
     WHERE "ProjeId" = c_proje_id OR "SandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar');
    INSERT INTO pa711_sil SELECT 'SandikDuzeltmeKayitlari', "Id" FROM "SandikDuzeltmeKayitlari"
     WHERE "ProjeId" = c_proje_id OR "SandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar');
    INSERT INTO pa711_sil SELECT 'SandikTopluTasimaIslemleri', "Id" FROM "SandikTopluTasimaIslemleri"
     WHERE "ProjeId" = c_proje_id
        OR "KaynakSandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar')
        OR "HedefSandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar');
    INSERT INTO pa711_sil SELECT 'SandikUrunTransferleri', "Id" FROM "SandikUrunTransferleri"
     WHERE "ProjeId" = c_proje_id
        OR "CekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
        OR "KaynakSandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar')
        OR "HedefSandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar');
    INSERT INTO pa711_sil SELECT 'HareketGecmisleri', "Id" FROM "HareketGecmisleri"
     WHERE "ProjeId" = c_proje_id
        OR ("ReferansTipi" = 'Ceki' AND "ReferansId" IN (SELECT id::text FROM pa711_sil WHERE tablo = 'Cekiler'))
        OR ("ReferansTipi" = 'CekiSatiri' AND "ReferansId" IN (SELECT id::text FROM pa711_sil WHERE tablo = 'CekiSatirlari'))
        OR ("ReferansTipi" = 'Sandik' AND "ReferansId" IN (SELECT id::text FROM pa711_sil WHERE tablo = 'Sandiklar'));
    INSERT INTO pa711_sil SELECT 'HareketGecmisleriArsiv', "Id" FROM "HareketGecmisleriArsiv"
     WHERE "ProjeId" = c_proje_id OR "ProjeNo" = c_proje_no;
    INSERT INTO pa711_sil SELECT 'ProjeFotografBaglantilari', "Id" FROM "ProjeFotografBaglantilari" WHERE "ProjeId" = c_proje_id;
    INSERT INTO pa711_sil SELECT 'OnayBekleyenIslemler', "Id" FROM "OnayBekleyenIslemler"
     WHERE "ProjeId" = c_proje_id
        OR ("ReferansTipi" = 'Proje' AND "ReferansId" = c_proje_id)
        OR ("ReferansTipi" = 'CekiSatiri' AND "ReferansId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari'))
        OR ("ReferansTipi" = 'Sandik' AND "ReferansId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar'))
        OR ("ReferansTipi" = 'CekiRevizyonTalebi' AND "ReferansId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiRevizyonTalepleri'));
    INSERT INTO pa711_sil SELECT 'Bildirimler', "Id" FROM "Bildirimler"
     WHERE ("ReferansTipi" = 'Ceki' AND "ReferansId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Cekiler'))
        OR ("ReferansTipi" = 'Proje' AND "ReferansId" = c_proje_id);
    INSERT INTO pa711_sil SELECT 'KullaniciBildirimleri', "Id" FROM "KullaniciBildirimleri"
     WHERE "BildirimId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Bildirimler');

    -- Ambalaj: projenin kayıtları ve (varsa) onların alt kayıtları.
    INSERT INTO pa711_sil SELECT 'AmbalajUretimKayitlari', "Id" FROM "AmbalajUretimKayitlari" WHERE "ProjeId" = c_proje_id;
    LOOP
        INSERT INTO pa711_sil
        SELECT 'AmbalajUretimKayitlari', a."Id" FROM "AmbalajUretimKayitlari" a
         WHERE a."UstKayitId" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari')
        ON CONFLICT DO NOTHING;
        GET DIAGNOSTICS v_eklenen = ROW_COUNT;
        EXIT WHEN v_eklenen = 0;
    END LOOP;
    INSERT INTO pa711_sil SELECT 'AmbalajUretimHareketleri', "Id" FROM "AmbalajUretimHareketleri"
     WHERE "AmbalajUretimKaydiId" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari');
    INSERT INTO pa711_sil SELECT 'AmbalajUretimFormuSurumleri', "Id" FROM "AmbalajUretimFormuSurumleri" WHERE "ProjeId" = c_proje_id;
    INSERT INTO pa711_sil SELECT 'AmbalajUretimFormuKayitlari', "Id" FROM "AmbalajUretimFormuKayitlari"
     WHERE "AmbalajUretimKaydiId" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari')
        OR "FormSurumuId" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimFormuSurumleri');
    INSERT INTO pa711_sil SELECT 'AmbalajUretimGerceklesmeleri', "Id" FROM "AmbalajUretimGerceklesmeleri"
     WHERE "ProjeId" = c_proje_id
        OR "AmbalajUretimKaydiId" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari');
    INSERT INTO pa711_sil SELECT 'AmbalajKaynakSenkronizasyonKuyrugu', "ProjeId" FROM "AmbalajKaynakSenkronizasyonKuyrugu"
     WHERE "ProjeId" = c_proje_id;

    -- Finans: projenin iş kayıtları ve Ambalaj kayıtlarından aktarılanlar (kaynak = Ambalaj iş akışı kimliği).
    INSERT INTO pa711_sil SELECT 'FinansIsKayitlari', f."Id" FROM "FinansIsKayitlari" f
     WHERE f."ProjeId" = c_proje_id
        OR (f."KaynakTuru" = 'AMBALAJURETIM' AND f."KaynakKayitId" IN (
                SELECT a."IsAkisKimligi"::text FROM "AmbalajUretimKayitlari" a
                 WHERE a."Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari')));
    INSERT INTO pa711_sil SELECT 'FinansDegisiklikGecmisleri', "Id" FROM "FinansDegisiklikGecmisleri"
     WHERE "VarlikTuru" = 'FinansIsKaydi' AND "VarlikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'FinansIsKayitlari');
    INSERT INTO pa711_sil SELECT 'FinansKaynakBastirmalari', b."Id" FROM "FinansKaynakBastirmalari" b
     WHERE b."KaynakTuru" = 'AMBALAJURETIM' AND b."KaynakKayitId" IN (
            SELECT a."IsAkisKimligi"::text FROM "AmbalajUretimKayitlari" a
             WHERE a."Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari'));

    -- 3) Güvenlik kontrolleri.
    FOR r IN SELECT k.key AS tablo, k.value::bigint AS beklenen,
                    (SELECT count(*) FROM pa711_sil s WHERE s.tablo = k.key) AS bulunan
               FROM jsonb_each_text(c_beklenen) k LOOP
        IF r.bulunan <> r.beklenen THEN
            v_hatalar := v_hatalar || format(E'\n  %s: beklenen %s, bulunan %s', r.tablo, r.beklenen, r.bulunan);
        END IF;
    END LOOP;
    IF v_hatalar <> '' THEN
        RAISE EXCEPTION 'Proje 07.12.2026 sayımından sonra değişmiş; envanter yeniden alınmalı. Hiçbir şey değişmedi.%', v_hatalar;
    END IF;

    FOR r IN
        SELECT 'Sandığa konan ürün (KonulanAdet > 0)' AS ad, count(*) AS n FROM "SandikIcerikleri"
         WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'SandikIcerikleri') AND "KonulanAdet" > 0
        UNION ALL SELECT 'Sevkiyatlar', count(*) FROM "Sevkiyatlar" WHERE "ProjeId" = c_proje_id
        UNION ALL SELECT 'SevkiyatSandiklari', count(*) FROM "SevkiyatSandiklari"
         WHERE "SandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar')
        UNION ALL SELECT 'SahaAktarimlari', count(*) FROM "SahaAktarimlari"
         WHERE c_proje_id IN ("KaynakProjeId", "SahaProjeId", "KaynakSahaProjeId")
        UNION ALL SELECT 'SahaAktarimKalemleri', count(*) FROM "SahaAktarimKalemleri"
         WHERE c_proje_id IN ("KaynakProjeId", "SahaProjeId")
            OR "KaynakCekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
            OR "SahaCekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
        UNION ALL SELECT 'SahaTasimaKalemleri', count(*) FROM "SahaTasimaKalemleri"
         WHERE c_proje_id IN ("KaynakSahaProjeId", "HedefSahaProjeId")
            OR "KaynakCekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
            OR "SahaCekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
        UNION ALL SELECT 'ProjeTransferleri', count(*) FROM "ProjeTransferleri"
         WHERE c_proje_id IN ("KaynakProjeId", "HedefProjeId")
            OR "KaynakCekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
            OR "HedefCekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
        UNION ALL SELECT 'StokHareketleri', count(*) FROM "StokHareketleri"
         WHERE "ProjeId" = c_proje_id OR "CekiSatiriId" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari')
        UNION ALL SELECT 'YuklemePlanProjeleri', count(*) FROM "YuklemePlanProjeleri" WHERE "ProjeId" = c_proje_id
        UNION ALL SELECT 'YuklemePlanYukleri', count(*) FROM "YuklemePlanYukleri"
         WHERE "ProjeId" = c_proje_id OR "SandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar')
        UNION ALL SELECT 'YuklemeOturumYukleri', count(*) FROM "YuklemeOturumYukleri"
         WHERE "SandikId" IN (SELECT id FROM pa711_sil WHERE tablo = 'Sandiklar')
        UNION ALL SELECT 'Finans iş kaydı iptal dışı ya da kaynağı aktif', count(*) FROM "FinansIsKayitlari"
         WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'FinansIsKayitlari') AND ("Durum" <> 6 OR "KaynakAktif")
        UNION ALL SELECT 'FinansSiparisKalemleri', count(*) FROM "FinansSiparisKalemleri"
         WHERE "FinansIsKaydiId" IN (SELECT id FROM pa711_sil WHERE tablo = 'FinansIsKayitlari')
        UNION ALL SELECT 'FinansPoOnayTalepleri', count(*) FROM "FinansPoOnayTalepleri"
         WHERE "ProjeId" = c_proje_id OR "Id" IN (SELECT "PoOnayTalebiId" FROM "FinansIsKayitlari"
                                                   WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'FinansIsKayitlari'))
        UNION ALL SELECT 'FinansBelgeleri', count(*) FROM "FinansBelgeleri"
         WHERE "HedefId" IN (SELECT id FROM pa711_sil WHERE tablo = 'FinansIsKayitlari')
        UNION ALL SELECT 'FinansGiderleri', count(*) FROM "FinansGiderleri" WHERE "ProjeId" = c_proje_id
        UNION ALL SELECT 'FinansDuzenliIsleri', count(*) FROM "FinansDuzenliIsleri" WHERE "ProjeId" = c_proje_id
        UNION ALL SELECT 'Ambalaj kaydı Tamamlandı / üretime alınmış / finans tarihi dolu', count(*) FROM "AmbalajUretimKayitlari"
         WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari')
           AND ("UretimDurumu" = 3 OR "UretimeAlindi" OR "FinansTarihi" IS NOT NULL)
    LOOP
        IF r.n > 0 THEN
            v_hatalar := v_hatalar || format(E'\n  %s: %s', r.ad, r.n);
        END IF;
    END LOOP;
    IF v_hatalar <> '' THEN
        RAISE EXCEPTION 'Bu betikle silinmeyecek bağlar var; hiçbir şey değişmedi.%', v_hatalar;
    END IF;

    -- Silinecek satırlara listede olmayan bir satırdan yabancı anahtarla işaret ediliyor mu? (her FK, sonradan eklenenler dahil)
    FOR r IN
        SELECT kc.relname AS kaynak, ka.attname AS kolon, hc.relname AS hedef, c.confdeltype AS kural
          FROM pg_constraint c
          JOIN pg_class kc ON kc.oid = c.conrelid
          JOIN pg_class hc ON hc.oid = c.confrelid
          JOIN pg_attribute ka ON ka.attrelid = c.conrelid AND ka.attnum = c.conkey[1]
         WHERE c.contype = 'f' AND c.connamespace = 'public'::regnamespace AND cardinality(c.conkey) = 1
           AND hc.relname IN (SELECT DISTINCT tablo FROM pa711_sil)
    LOOP
        SELECT a.attname INTO v_pk
          FROM pg_index i JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
         WHERE i.indrelid = format('%I', r.kaynak)::regclass AND i.indisprimary;
        EXECUTE format(
            'SELECT count(*) FROM %I x WHERE x.%I IN (SELECT id FROM pa711_sil WHERE tablo = %L)
               AND NOT EXISTS (SELECT 1 FROM pa711_sil s WHERE s.tablo = %L AND s.id = x.%I)',
            r.kaynak, r.kolon, r.hedef, r.kaynak, v_pk) INTO v_n;
        IF v_n > 0 THEN
            v_hatalar := v_hatalar || format(E'\n  %s.%s -> %s (ON DELETE %s): %s satır', r.kaynak, r.kolon, r.hedef, r.kural, v_n);
        END IF;
    END LOOP;
    IF v_hatalar <> '' THEN
        RAISE EXCEPTION 'Silinecek satırlara başka kayıtlardan işaret ediliyor; hiçbir şey değişmedi.%', v_hatalar;
    END IF;

    IF EXISTS (SELECT tablo FROM pa711_sil EXCEPT SELECT unnest(c_sira)) THEN
        RAISE EXCEPTION 'Silme sırasında olmayan tablo: %',
            (SELECT string_agg(tablo, ', ') FROM (SELECT tablo FROM pa711_sil EXCEPT SELECT unnest(c_sira)) x);
    END IF;

    -- 4) Önizleme.
    RAISE NOTICE 'Silinecek proje: Id %, %', c_proje_id, c_proje_no;
    FOR r IN SELECT t.tablo, count(s.id) AS n FROM unnest(c_sira) WITH ORDINALITY t(tablo, sira)
               LEFT JOIN pa711_sil s ON s.tablo = t.tablo GROUP BY t.tablo, t.sira ORDER BY t.sira LOOP
        RAISE NOTICE '  % : %', rpad(r.tablo, 36), r.n;
    END LOOP;
    RAISE NOTICE '  % : %', rpad('TOPLAM', 36), (SELECT count(*) FROM pa711_sil);

    IF v_onay IS DISTINCT FROM current_database() THEN
        RAISE EXCEPTION 'ÖNİZLEME: hiçbir şey değişmedi (bağlı veritabanı "%", onay "%"). Silmek için aynı pencerede önce SET uc_k.pa711_08_sil = ''%''; çalıştırın.',
            current_database(), coalesce(v_onay, ''), current_database();
    END IF;

    -- 5) Bütün tabloların "önce" sayımı (başka hiçbir tablonun değişmediğini sonda kanıtlamak için).
    CREATE TEMP TABLE pa711_sayim (tablo text PRIMARY KEY, once bigint NOT NULL, sonra bigint) ON COMMIT DROP;
    FOR r IN SELECT c.relname FROM pg_class c
              WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'p') LOOP
        EXECUTE format('SELECT count(*) FROM %I', r.relname) INTO v_n;
        INSERT INTO pa711_sayim (tablo, once) VALUES (r.relname, v_n);
    END LOOP;

    -- 6) Yedek: silinen her satır olduğu gibi (jsonb).
    CREATE TABLE IF NOT EXISTS "_Yedek_20261207_01_PA711_08" (
        "Tablo"       text   NOT NULL,
        "KayitId"     bigint NOT NULL,
        "Satir"       jsonb  NOT NULL,
        "YedekTarihi" timestamp without time zone NOT NULL
    );
    FOR r IN SELECT DISTINCT tablo FROM pa711_sil LOOP
        SELECT a.attname INTO v_pk
          FROM pg_index i JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
         WHERE i.indrelid = format('%I', r.tablo)::regclass AND i.indisprimary;
        EXECUTE format(
            'INSERT INTO "_Yedek_20261207_01_PA711_08" ("Tablo", "KayitId", "Satir", "YedekTarihi")
             SELECT %L, x.%I, to_jsonb(x), now() AT TIME ZONE ''Europe/Istanbul'' FROM %I x
              WHERE x.%I IN (SELECT id FROM pa711_sil WHERE tablo = %L)',
            r.tablo, v_pk, r.tablo, v_pk, r.tablo);
        GET DIAGNOSTICS v_n = ROW_COUNT;
        IF v_n <> (SELECT count(*) FROM pa711_sil WHERE tablo = r.tablo) THEN
            RAISE EXCEPTION 'Yedek eksik: % (% satır yazıldı)', r.tablo, v_n;
        END IF;
    END LOOP;

    -- 7) Küme içi öz-başvuruları boşalt (aynı DELETE içinde RESTRICT öz-FK'sına takılmamak için).
    UPDATE "AmbalajUretimKayitlari" SET "UstKayitId" = NULL
     WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimKayitlari') AND "UstKayitId" IS NOT NULL;
    UPDATE "AmbalajUretimGerceklesmeleri" SET "OncekiSurumId" = NULL
     WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'AmbalajUretimGerceklesmeleri') AND "OncekiSurumId" IS NOT NULL;
    UPDATE "Cekiler" SET "KaynakCekiId" = NULL
     WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'Cekiler') AND "KaynakCekiId" IS NOT NULL;
    UPDATE "CekiSatirlari" SET "KaynakCekiSatiriId" = NULL
     WHERE "Id" IN (SELECT id FROM pa711_sil WHERE tablo = 'CekiSatirlari') AND "KaynakCekiSatiriId" IS NOT NULL;

    -- 8) Silme, FK sırasıyla; her tabloda silinen sayı önizlemedekiyle aynı olmalı.
    FOR r IN SELECT t.tablo FROM unnest(c_sira) WITH ORDINALITY t(tablo, sira) ORDER BY t.sira LOOP
        SELECT a.attname INTO v_pk
          FROM pg_index i JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[0]
         WHERE i.indrelid = format('%I', r.tablo)::regclass AND i.indisprimary;
        EXECUTE format('DELETE FROM %I WHERE %I IN (SELECT id FROM pa711_sil WHERE tablo = %L)', r.tablo, v_pk, r.tablo);
        GET DIAGNOSTICS v_n = ROW_COUNT;
        IF r.tablo = 'AmbalajKaynakSenkronizasyonKuyrugu' THEN
            -- Sandık silme tetikleyicisi 470 için kuyruk satırı yazmış olabilir (önceden yoksa yeni satır): onu da sil.
            DELETE FROM "AmbalajKaynakSenkronizasyonKuyrugu" WHERE "ProjeId" = c_proje_id;
        ELSIF v_n <> (SELECT count(*) FROM pa711_sil WHERE tablo = r.tablo) THEN
            RAISE EXCEPTION 'Silinen sayı uyuşmuyor: % (beklenen %, silinen %)', r.tablo,
                (SELECT count(*) FROM pa711_sil WHERE tablo = r.tablo), v_n;
        END IF;
    END LOOP;

    -- 9) Doğrulama.
    -- 9a) Bütün tablolar: sonra = önce − silinen; başka hiçbir tabloda satır değişmedi.
    FOR r IN SELECT tablo FROM pa711_sayim LOOP
        EXECUTE format('SELECT count(*) FROM %I', r.tablo) INTO v_n;
        UPDATE pa711_sayim SET sonra = v_n WHERE tablo = r.tablo;
    END LOOP;
    SELECT string_agg(format('%s: önce %s, silinen %s, sonra %s', y.tablo, y.once, coalesce(s.n, 0), y.sonra), E'\n  ')
      INTO v_hatalar
      FROM pa711_sayim y
      LEFT JOIN (SELECT tablo, count(*) AS n FROM pa711_sil GROUP BY tablo) s ON s.tablo = y.tablo
     WHERE y.sonra <> y.once - coalesce(s.n, 0);
    IF v_hatalar IS NOT NULL THEN
        RAISE EXCEPTION E'Doğrulama başarısız, geri alınıyor:\n  %', v_hatalar;
    END IF;

    -- 9b) Hiçbir "...ProjeId" kolonunda (FK'lı ya da FK'sız) 470 kalmadı.
    v_hatalar := '';
    FOR r IN SELECT c.table_name, c.column_name FROM information_schema.columns c
               JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name
              WHERE c.table_schema = 'public' AND t.table_type = 'BASE TABLE' AND c.data_type = 'integer'
                AND c.column_name LIKE '%ProjeId' AND c.table_name NOT LIKE '\_Yedek\_%' LOOP
        EXECUTE format('SELECT count(*) FROM %I WHERE %I = %s', r.table_name, r.column_name, c_proje_id) INTO v_n;
        IF v_n > 0 THEN
            v_hatalar := v_hatalar || format(E'\n  %s.%s: %s', r.table_name, r.column_name, v_n);
        END IF;
    END LOOP;
    IF v_hatalar <> '' THEN
        RAISE EXCEPTION 'Doğrulama başarısız, proje 470 izi kaldı; geri alınıyor:%', v_hatalar;
    END IF;

    RAISE NOTICE 'Tamam: % satır silindi ve "_Yedek_20261207_01_PA711_08" tablosuna yazıldı; başka tablo değişmedi.',
        (SELECT count(*) FROM pa711_sil);
END $$;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261207_01_PA711_08_Proje_Silme', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
