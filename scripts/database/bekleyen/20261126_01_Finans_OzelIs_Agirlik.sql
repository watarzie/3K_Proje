-- =====================================================================================
-- 39 · Tek seferlik (özel) işte sandık ağırlığı: net ve brüt kg (26 Kasım 2026)
--
-- FinansIsKayitlari."NetKg" ve "GrossKg": numeric(18,3), boş olabilir. Sandıktaki ağırlıkla (Sandiklar.NetKg /
-- Sandiklar.GrossKg) aynı mantık: net ve brüt ayrı ve isteğe bağlıdır. Tek Seferlik İş formundaki isteğe bağlı
-- "Sandık bilgisi" bölümünde boy/en/yükseklik (mm; kolonlar zaten var) ile birlikte elle girilir. Yalnız bilgi
-- amaçlıdır: tutar, m³ ve fiyatlandırma hesabına girmez; liste ve raporlarda (aylık rapor, işler raporu) yazılır. Var
-- olan kayıtlar boş kalır.
--
-- Yıkıcı değildir, tekrar çalıştırılabilir: kolon varsa eklenmez. Boş kolon eklemek tabloyu yeniden yazmaz.
-- Yeni API'den önce uygulanır (yeni API bu kolonları okur ve yazar); eski API çalışırken uygulanabilir (eski API
-- kolonları okumaz). Finans tablosuna kolon ekler; Ambalaj tablosuna dokunmaz.
-- =====================================================================================
BEGIN;

ALTER TABLE "FinansIsKayitlari" ADD COLUMN IF NOT EXISTS "NetKg" numeric(18,3) NULL;
ALTER TABLE "FinansIsKayitlari" ADD COLUMN IF NOT EXISTS "GrossKg" numeric(18,3) NULL;

-- Betik kaydı (README "Betik kaydı"): bu betiğin bu veritabanında çalıştığını aynı transaction içinde yazar.
CREATE TABLE IF NOT EXISTS "BetikKayitlari" (
    "BetikAdi"       text PRIMARY KEY,
    "UygulamaTarihi" timestamp without time zone NOT NULL,
    "Uygulayan"      text NOT NULL
);
INSERT INTO "BetikKayitlari" ("BetikAdi", "UygulamaTarihi", "Uygulayan")
VALUES ('20261126_01_Finans_OzelIs_Agirlik', now() AT TIME ZONE 'Europe/Istanbul', current_user)
ON CONFLICT ("BetikAdi") DO NOTHING;

COMMIT;
