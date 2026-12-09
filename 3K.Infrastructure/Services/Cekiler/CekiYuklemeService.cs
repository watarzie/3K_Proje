using System.Globalization;
using ClosedXML.Excel;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace _3K.Infrastructure.Services.Cekiler;

/// <summary>
/// Projenin ana çekisini Excel dosyasından yükler: proje, çeki, satırlar, sandıklar, tahsisler ve proje müdürü.
/// <para>
/// Yükleme tek transaction değildir (mevcut yapı: adım adım <c>SaveChanges</c>). Proje müdürü bu yüzden en son kayıtta
/// bağlanır: çekideki ad başta kullanıcıyla eşlenir (<see cref="ProjeMuduruEslesmeKurali"/>; kapsam denetimi de bu
/// eşleşmeyi kullanır), proje bağı, ham ad izi ve hareket kaydı sandık içerikleriyle aynı son <c>SaveChanges</c>'te yazılır.
/// Arada hata olursa yarım yüklenen proje müdür bağı taşımaz. Kullanıcı oluşturulmaz.
/// </para>
/// </summary>
internal sealed class CekiYuklemeService(
    IUnitOfWork unitOfWork,
    AppDbContext context,
    IProjeMuduruService projeMuduruService,
    ICurrentUserService currentUser,
    IProjeGorunurlukService gorunurluk) : ICekiYuklemeService
{
    /// <summary>Saklanan adın istemciden gelen kısmı; önek ve uzantıyla birlikte dosya sistemi sınırının altında kalır.</summary>
    private const int AzamiDosyaGovdesiUzunlugu = 120;

    public async Task<CekiYuklemeSonucu> CekiYukleAsync(
        Stream excelDosya,
        string dosyaAdi,
        CancellationToken cancellationToken = default)
    {
        // 1. Stream'i MemoryStream'e kopyala
        using var memoryStream = new MemoryStream();
        await excelDosya.CopyToAsync(memoryStream);
        var dosyaBytes = memoryStream.ToArray();

        Proje? proje = null;
        var projeRepo = unitOfWork.GetRepository<Proje>();
        string dosyaYolu = string.Empty;
        Ceki? ceki = null;
        var projeMuduru = new ProjeMuduruAtamasi(null, null, ProjeMuduruDurumu.CekideYok);

        // Dosyayı hafızaya sadece 1 KERE alıyoruz
        // ClosedXML resim adlarında özel karakter kabul etmiyor — önce temizle
        var cleanedBytes = CekiExcelOkuyucu.SanitizePictureNames(dosyaBytes);
        using (var excelStream = new MemoryStream(cleanedBytes))
        using (var workbook = new XLWorkbook(excelStream))
        {
            string NormalizeName(string name)
            {
                if (string.IsNullOrWhiteSpace(name)) return "";
                return name.Trim().ToUpper(new System.Globalization.CultureInfo("tr-TR"))
                    .Replace("Ç", "C").Replace("Ş", "S").Replace("İ", "I").Replace("Ö", "O").Replace("Ü", "U").Replace("Ğ", "G");
            }

            IXLWorksheet? worksheet = null;
            var allSheets = workbook.Worksheets.ToList();

            // Çıktı sayfasını bul
            foreach (var ws in allSheets)
            {
                if (CekiExcelOkuyucu.NormalizeExcelText(ws.Name) == "CIKTI SAYFASI" || NormalizeName(ws.Name) == "CIKTI SAYFASI")
                {
                    worksheet = ws;
                    break;
                }
            }

            if (worksheet == null)
            {
                foreach (var ws in allSheets)
                {
                    var nName = CekiExcelOkuyucu.NormalizeExcelText(ws.Name);
                    var legacyName = NormalizeName(ws.Name);
                    if ((nName.Contains("CIKTI") || legacyName.Contains("CIKTI")) && !nName.Contains("YDK") && !nName.Contains("YEDEK"))
                    {
                        worksheet = ws;
                        break;
                    }
                }
            }

            if (worksheet == null)
                throw new Exception("Excel dosyasında 'ÇIKTI SAYFASI' bulunamadı!");

            // --- 2. BAŞLIK BİLGİLERİNİ OKUMA ---
            string fbNo = string.Empty;
            for (int r = 1; r <= 10; r++)
            {
                for (int c = 1; c <= 8; c++)
                {
                    var val = worksheet.Cell(r, c).GetString().ToUpper().Trim();
                    if (val.Contains("FB NO") || val.Contains("SERIAL NO"))
                    {
                        fbNo = worksheet.Cell(r, c + 1).GetString().Trim();
                        if (string.IsNullOrWhiteSpace(fbNo))
                            fbNo = worksheet.Cell(r, c + 2).GetString().Trim();
                        break;
                    }
                }
                if (!string.IsNullOrWhiteSpace(fbNo)) break;
            }

            if (string.IsNullOrWhiteSpace(fbNo))
                throw new Exception("Excel şablonunda FB NO (Proje Adı) bulunamadı.");

            proje = await context.Projeler.FirstOrDefaultAsync(p => p.FBNo == fbNo || p.ProjeNo == fbNo) as Proje;

            // Proje müdürü (K-065): çekideki ad bir kez okunur ve kullanıcıyla eşlenir; kapsam denetimi ve atama aynı sonucu
            // kullanır.
            var eslesme = (await projeMuduruService.EslesmeKuraliAsync(cancellationToken))
                .Eslestir(CekiExcelOkuyucu.OkuProjeMuduru(workbook));

            // Görünürlük (Y-21): kapsamı sınırlı kullanıcı yazmadan ve "zaten yüklenmiş" denetiminden önce reddedilir.
            await KapsamiDenetleAsync(proje, eslesme, cancellationToken);

            if (proje == null)
            {
                proje = new Proje { ProjeNo = fbNo, FBNo = fbNo, DurumId = (int)ProjeDurum.Hazirlaniyor };
                await projeRepo.AddAsync(proje);
                await unitOfWork.SaveChangesAsync();
            }
            else
            {
                // Proje bulundu, çeki tekrar yüklemeyi engelle
                var cekiVarMi = await context.Cekiler.AnyAsync(c => c.ProjeId == proje.Id);
                if (cekiVarMi)
                    throw new Exception($"Bu projeye ({proje.ProjeNo}) ait çeki listesi daha önce yüklenmiş! Aynı proje iki kez yüklenemez.");
            }

            var musteri = worksheet.Cell(2, 6).GetString().Trim();
            if (!string.IsNullOrWhiteSpace(musteri)) proje.Musteri = musteri;

            var lokasyon = worksheet.Cell(4, 6).GetString().Trim();
            if (!string.IsNullOrWhiteSpace(lokasyon)) proje.Lokasyon = lokasyon;

            for (int c = 10; c <= 16; c++)
            {
                var val = worksheet.Cell(4, c).GetString().Trim();
                if (val.StartsWith("T0") || val.StartsWith("T1")) { proje.OlcuResmiNo = val; break; }
            }
            for (int c = 10; c <= 16; c++)
            {
                var val = worksheet.Cell(3, c).GetString().Trim();
                if (val.StartsWith("T0") || val.StartsWith("T1")) { proje.NakilOlcuResmiNo = val; break; }
            }
            for (int c = 10; c <= 16; c++)
            {
                var val = worksheet.Cell(2, c).GetString().Trim();
                if (val.StartsWith("T0") || val.StartsWith("T1")) { proje.SonMontajResmiNo = val; break; }
            }

            projeRepo.Update(proje);
            await unitOfWork.SaveChangesAsync();

            // --- 3. DOSYAYI KAYDETME ---
            var uploadsDir = Path.Combine(
                Directory.GetCurrentDirectory(), "Uploads", proje.Id.ToString(CultureInfo.InvariantCulture));
            dosyaYolu = KaliciDosyaYolu(uploadsDir, dosyaAdi);
            Directory.CreateDirectory(uploadsDir);
            await File.WriteAllBytesAsync(dosyaYolu, dosyaBytes);

            // --- 4. ÇEKİ KAYDI ---
            var cekiRepo = unitOfWork.GetRepository<Ceki>();
            ceki = new Ceki { ProjeId = proje.Id, OrijinalDosyaYolu = dosyaYolu };
            await cekiRepo.AddAsync(ceki);
            await unitOfWork.SaveChangesAsync();

            // --- 5. SATIRLARI OKUMA (MİLYON SATIR KORUMALI) ---
            var cekiSatiriRepo = unitOfWork.GetRepository<CekiSatiri>();
            var satirlar = new List<CekiSatiri>();

            // Sandık ismi eşleştirmesi: koliNo → sandıkIsmi
            var sandikIsimleri = new Dictionary<string, string>();
            var sandikBilgileri = CekiExcelOkuyucu.OkuCekiListesiSandikBilgileri(workbook);

            int baslangicSatir = 6;
            for (int r = 1; r <= 20; r++)
            {
                var cellVal = worksheet.Cell(r, 1).GetString().Trim();
                if (int.TryParse(cellVal, out _))
                {
                    baslangicSatir = r;
                    break;
                }
            }

            var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? baslangicSatir;
            var pozNoKolon = CekiExcelOkuyucu.BulCiktiPozNoKolonu(worksheet, baslangicSatir - 1);

            int ardisikBosSatirSayisi = 0;
            const int MAX_BOS_SATIR_TOLERANSI = 15; // 15 boş satırda okumayı kes

            for (int r = baslangicSatir; r <= lastRow; r++)
            {
                var row = worksheet.Row(r);

                if (row.IsEmpty())
                {
                    ardisikBosSatirSayisi++;
                    if (ardisikBosSatirSayisi > MAX_BOS_SATIR_TOLERANSI) break;
                    continue;
                }

                var barkod = row.Cell(3).GetString().Trim();
                var tanim = row.Cell(4).GetString().Trim();

                if (string.IsNullOrWhiteSpace(tanim) && string.IsNullOrWhiteSpace(barkod))
                {
                    ardisikBosSatirSayisi++;
                    if (ardisikBosSatirSayisi > MAX_BOS_SATIR_TOLERANSI) break;
                    continue;
                }

                ardisikBosSatirSayisi = 0;

                int siraNo = satirlar.Count + 1;
                var siraNoStr = row.Cell(1).GetString().Trim();
                if (int.TryParse(siraNoStr, out int parsedSira)) siraNo = parsedSira;

                var koliNo = CekiExcelOkuyucu.NormalizeKoliNo(row.Cell(5).GetString().Trim());

                int istenenAdet = 0;
                try
                {
                    var miktarStr = row.Cell(6).GetString().Trim();
                    if (!string.IsNullOrWhiteSpace(miktarStr) && double.TryParse(miktarStr, out double m))
                        istenenAdet = (int)m;
                }
                catch { }

                var birim = row.Cell(7).GetString().Trim();
                int birimId = CekiExcelOkuyucu.ParseBirimToId(birim);

                var olcuResmiPozNo = pozNoKolon.HasValue
                    ? row.Cell(pozNoKolon.Value).GetString().Trim()
                    : string.Empty;
                var remarks = row.Cell(13).GetString().Trim();

                // SANDIK İSMİ — son anlamlı sütundan oku (sütun 14+)
                var sandikIsmi = string.Empty;
                for (int c = 14; c <= 20; c++)
                {
                    var hdr = worksheet.Cell(baslangicSatir - 1, c).GetString().Trim().ToUpper();
                    if (hdr.Contains("SANDIK") && (hdr.Contains("İSMİ") || hdr.Contains("ISMI") || hdr.Contains("DESCRIPTION")))
                    {
                        sandikIsmi = row.Cell(c).GetString().Trim();
                        break;
                    }
                    // Başlığı bulamazsak son sütunu kontrol et
                    var val = row.Cell(c).GetString().Trim();
                    if (!string.IsNullOrWhiteSpace(val) && c >= 14)
                    {
                        sandikIsmi = val;
                    }
                }

                // Sandık ismi eşleştirmesi — ilk görülen ismi kaydet
                if (!string.IsNullOrWhiteSpace(koliNo) && !string.IsNullOrWhiteSpace(sandikIsmi))
                {
                    if (!sandikIsimleri.ContainsKey(koliNo))
                        sandikIsimleri[koliNo] = sandikIsmi;
                }

                var satir = new CekiSatiri
                {
                    CekiId = ceki.Id,
                    SiraNo = siraNo,
                    BarkodNo = barkod,
                    OlcuResmiPozNo = string.IsNullOrWhiteSpace(olcuResmiPozNo) ? null : olcuResmiPozNo,
                    Aciklama = tanim,
                    CekideGecenSandikNo = koliNo,
                    IstenenAdet = istenenAdet,
                    BirimId = birimId,
                    Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks,
                    DurumId = (int)UrunDurum.Bekliyor,
                    // Madde 4: İlk yükleme durumu — Grid durumu "Gelmedi" olarak başlar
                    GridDurumuId = (int)GridDurum.Gelmedi,
                    FiiliSandikNo = koliNo
                };
                satirlar.Add(satir);
                await cekiSatiriRepo.AddAsync(satir);
            }

            await unitOfWork.SaveChangesAsync();

            // --- 6. SANDIK GRUPLAMA VE OLUŞTURMA ---
            var sandikRepo = unitOfWork.GetRepository<Sandik>();
            var sandikIcerikRepo = unitOfWork.GetRepository<SandikIcerik>();
            var benzersizSandiklar = satirlar.GroupBy(s => CekiExcelOkuyucu.NormalizeKoliNo(s.CekideGecenSandikNo));

            foreach (var grup in benzersizSandiklar)
            {
                if (string.IsNullOrWhiteSpace(grup.Key)) continue;

                sandikBilgileri.TryGetValue(grup.Key, out var sandikBilgisi);

                var sandik = new Sandik
                {
                    ProjeId = proje.Id,
                    SandikNo = grup.Key,
                    Ad = sandikBilgisi?.SandikIsmi ?? (sandikIsimleri.TryGetValue(grup.Key, out var isim) ? isim : null),
                    AdIngilizce = sandikBilgisi?.SandikIsmiIngilizce,
                    DurumId = (int)SandikDurum.Hazirlaniyor,
                    En = sandikBilgisi?.En,
                    Boy = sandikBilgisi?.Boy,
                    Yukseklik = sandikBilgisi?.Yukseklik,
                    NetKg = sandikBilgisi?.NetKg,
                    GrossKg = sandikBilgisi?.GrossKg
                };
                await sandikRepo.AddAsync(sandik);
                await unitOfWork.SaveChangesAsync();

                foreach (var satir in grup)
                {
                    var icerik = new SandikIcerik
                    {
                        SandikId = sandik.Id,
                        CekiSatiriId = satir.Id,
                        TahsisMiktari = satir.IstenenAdet,
                        KonulanAdet = 0,
                        EksikAdet = 0
                    };
                    await sandikIcerikRepo.AddAsync(icerik);
                }
            }

            // Proje müdürü (Madde 2, K-065): çekideki ad tek bir kullanıcıyla eşleştiyse proje ona atanır; eşleşmezse ya da
            // çekide yoksa proje müdürsüz yüklenir (hata değildir); bağlanılan projenin müdürü varsa değişmez. Bağ, ham ad izi
            // ve hareket kaydı sandık içerikleriyle aynı son kayıtta yazılır (sınıf özeti).
            projeMuduru = ProjeMuduruAta(proje, eslesme);
            if (projeMuduru.Durum == ProjeMuduruDurumu.MevcutKorundu)
            {
                var mevcutKullaniciId = proje.ProjeMuduruKullaniciId;
                projeMuduru = projeMuduru with
                {
                    KullaniciAdSoyad = await context.Kullanicilar.AsNoTracking()
                        .Where(k => k.Id == mevcutKullaniciId)
                        .Select(k => k.AdSoyad)
                        .FirstOrDefaultAsync(cancellationToken)
                };
            }
            else if (projeMuduru.KullaniciId is int mudurId && currentUser.UserId is int kullaniciId)
            {
                // Hareketin kullanıcısı zorunlu ve yabancı anahtarlıdır; oturumsuz çağrıda (yalnız testler) iz yazılmaz.
                await unitOfWork.GetRepository<HareketGecmisi>().AddAsync(ProjeMuduruHareketi.Atandi(
                    proje,
                    mudurId,
                    projeMuduru.KullaniciAdSoyad!,
                    eskiAdSoyad: null,
                    kullaniciId,
                    "çeki yüklemesi"));
            }

            await unitOfWork.SaveChangesAsync();
        }

        return new CekiYuklemeSonucu
        {
            Ceki = ceki,
            ProjeMuduruAdi = projeMuduru.CekidekiAd,
            ProjeMuduruKullaniciAdSoyad = projeMuduru.KullaniciAdSoyad,
            ProjeMuduruDurumu = projeMuduru.Durum
        };
    }

    /// <summary>
    /// Kapsamı sınırlı kullanıcının (<c>proje-tum-projeler</c> R'si olmayan) yüklemesi yalnız kendi kapsamında kalan
    /// projeye iner (Y-21). Var olan projenin müdürü kendisi değilse (müdürsüz dahil) ya da yeni projede çekideki ad
    /// kendisiyle eşleşmiyorsa (çekide ad yoksa, ad hiçbir kullanıcıya ya da birden çok kullanıcıya iniyorsa veya başka bir
    /// kullanıcıya iniyorsa) yükleme hiçbir şey yazılmadan 403 ile reddedilir: bütün projeleri görmeyen kullanıcı
    /// göremeyeceği proje oluşturmaz ve başkasına proje atayamaz. İki ret aynı metni taşır; proje numarası, müdür adı ve
    /// "zaten yüklenmiş" bilgisi yanıta girmez. Kapsamdaki projede kayıtlı müdür korunur.
    /// </summary>
    private async Task KapsamiDenetleAsync(Proje? proje, ProjeMuduruEslesmesi eslesme, CancellationToken cancellationToken)
    {
        var kapsam = await gorunurluk.KapsamAsync(cancellationToken);
        if (kapsam.TumProjeler)
            return;

        var hedefMudur = proje != null
            ? proje.ProjeMuduruKullaniciId
            : eslesme.Sonuc == ProjeMuduruEslesmeSonucu.Eslesti ? eslesme.KullaniciId : null;
        if (!ProjeGorunurlukKurali.Gorur(kapsam, hedefMudur))
            throw new IsKuraliException(ProjeGorunurlukKurali.CekiKapsamDisiMesaji, 403);
    }

    /// <summary>
    /// Çeki yüklemesinde projeye yapılan müdür ataması: çekideki ad (görünen biçimiyle), projenin müdürü olan kullanıcı ve
    /// sonucun durumu.
    /// </summary>
    internal readonly record struct ProjeMuduruAtamasi(
        string? CekidekiAd, string? KullaniciAdSoyad, ProjeMuduruDurumu Durum, int? KullaniciId = null);

    /// <summary>
    /// Projenin müdürünü çekideki adın eşleşmesinden atar (K-065). Atama yalnız projenin müdürü boşsa yapılır: bağlanılan
    /// projenin müdürü (elle atanmış olabilir) çekideki adla değişmez ve ham ad izi de olduğu gibi kalır. Müdürsüz projede
    /// çekideki geçerli ad eşleşse de eşleşmese de (görünen biçimiyle) <see cref="Proje.ProjeMuduru"/> izine yazılır: elle
    /// atamada bu yazılış hatırlanır. Kullanıcı yalnız ad tek bir kullanıcıyla eşleştiyse atanır.
    /// </summary>
    internal static ProjeMuduruAtamasi ProjeMuduruAta(Proje proje, ProjeMuduruEslesmesi eslesme)
    {
        if (proje.ProjeMuduruKullaniciId.HasValue)
            return new ProjeMuduruAtamasi(eslesme.GorunenAd, null, ProjeMuduruDurumu.MevcutKorundu);

        if (eslesme.GorunenAd is not null)
            proje.ProjeMuduru = eslesme.GorunenAd;

        return eslesme.Sonuc switch
        {
            ProjeMuduruEslesmeSonucu.Eslesti => Atandi(),
            ProjeMuduruEslesmeSonucu.KullaniciBulunamadi =>
                new ProjeMuduruAtamasi(eslesme.GorunenAd, null, ProjeMuduruDurumu.KullaniciBulunamadi),
            ProjeMuduruEslesmeSonucu.BirdenCokKullanici =>
                new ProjeMuduruAtamasi(eslesme.GorunenAd, null, ProjeMuduruDurumu.BirdenCokKullanici),
            _ => new ProjeMuduruAtamasi(null, null, ProjeMuduruDurumu.CekideYok)
        };

        ProjeMuduruAtamasi Atandi()
        {
            proje.ProjeMuduruKullaniciId = eslesme.KullaniciId;
            return new ProjeMuduruAtamasi(
                eslesme.GorunenAd, eslesme.KullaniciAdSoyad, ProjeMuduruDurumu.Atandi, eslesme.KullaniciId);
        }
    }

    /// <summary>
    /// Ana çeki dosyasının diskteki yolu. İstemcinin gönderdiği ad güvenilmezdir (yol parçası, mutlak yol,
    /// çalıştırılabilir uzantı içerebilir): ad sunucuda üretilir, istemci adından yalnız son parçanın gövdesi
    /// okunabilirlik için eklenir ve sonuç proje klasörünün içinde değilse yazılmaz.
    /// </summary>
    internal static string KaliciDosyaYolu(string projeKlasoru, string? dosyaAdi)
    {
        // Linux'ta '\' yol ayırıcı sayılmaz; Path.GetFileName tek başına yetmediği için iki ayırıcı da bölünür.
        var sonParca = (dosyaAdi ?? string.Empty)
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault() ?? string.Empty;

        var govde = Path.GetFileNameWithoutExtension(sonParca);
        foreach (var gecersiz in Path.GetInvalidFileNameChars())
            govde = govde.Replace(gecersiz, '_');
        govde = new string(govde.Where(karakter => !char.IsControl(karakter)).ToArray()).Trim(' ', '.');
        if (govde.Length == 0)
            govde = "ceki";
        if (govde.Length > AzamiDosyaGovdesiUzunlugu)
            govde = govde[..AzamiDosyaGovdesiUzunlugu];

        var kok = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projeKlasoru));
        var hedef = Path.GetFullPath(Path.Combine(
            kok,
            $"{TurkeyTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}_{govde}.xlsx"));

        var karsilastirma = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!hedef.StartsWith(kok + Path.DirectorySeparatorChar, karsilastirma))
            throw new IsKuraliException("Dosya adı geçersiz.");

        return hedef;
    }
}
