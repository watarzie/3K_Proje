-- =====================================================================================
-- Kapsamı sınırlı roller (SALT OKUNUR, Y-21): "proje-tum-projeler" (5277) izninde R ya da W'si olmayan roller.
--
-- Hiçbir şey değiştirmez. Bu rollerdeki kullanıcılar yalnız müdürü oldukları projeleri (Projeler.ProjeMuduruKullaniciId)
-- görür; hiçbir projenin müdürü olmayan kullanıcı hiçbir projeyi göremez. 20261205_01_Proje_Mudurleri.sql uygulandıktan
-- sonra, yeni API canlıya alınmadan önce ve rol yönetiminde 5277 değiştikten sonra 3K_Db düğümünden açılan sorgu
-- penceresinde çalıştırın. Beklenen: yalnız proje müdürü gibi bilinçli olarak sınırlanan roller listelenir. Admin rolü de
-- izni kaldırılırsa listelenir (Admin yetki bypass'ı değildir).
-- Sütunlar: rol; kullanici_sayisi (role atanmış kullanıcı); proje_muduru_olan_kullanici (en az bir projenin müdürü olan);
-- hicbir_projeyi_gormeyen (hiçbir projenin müdürü olmayan, yani hiçbir projeyi göremeyecek kullanıcı sayısı).
-- Kişisel veri (ad, e-posta) yazdırmaz; kullanıcıyı bulmak gerekirse rol yönetimi ekranından bakılır.
-- =====================================================================================

SELECT r."Id" AS rol_id,
       r."Ad" AS rol,
       count(k."Id") AS kullanici_sayisi,
       count(k."Id") FILTER (WHERE EXISTS (
           SELECT 1 FROM "Projeler" p WHERE p."ProjeMuduruKullaniciId" = k."Id")) AS proje_muduru_olan_kullanici,
       count(k."Id") FILTER (WHERE NOT EXISTS (
           SELECT 1 FROM "Projeler" p WHERE p."ProjeMuduruKullaniciId" = k."Id")) AS hicbir_projeyi_gormeyen
FROM "Roller" r
LEFT JOIN "Kullanicilar" k ON k."RolId" = r."Id"
WHERE NOT EXISTS (
    SELECT 1
    FROM "RolYetkileri" ry
    JOIN "MenuTanimlari" m ON m."Id" = ry."MenuTanimiId"
    JOIN "LookupYetkiTipleri" tip ON tip."Id" = ry."YetkiTipiId"
    WHERE ry."RolId" = r."Id"
      AND m."Kod" = 'proje-tum-projeler'
      AND tip."Deger" IN ('R', 'W'))
GROUP BY r."Id", r."Ad"
ORDER BY r."Id";
