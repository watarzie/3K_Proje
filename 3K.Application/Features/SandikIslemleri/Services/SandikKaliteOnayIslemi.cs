using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Services
{
    /// <summary>
    /// Kalite onayı yazımı (tekil ve toplu onay ve son eksik aktif kontrol maddesinin işaretlenmesi aynı adımları kullanır).
    /// Sandıkların Kapandı olduğunu çağıran denetler; transaction sınırını handler yönetir. Geçerli onayı olan sandığa yeni
    /// kayıt yazılmaz; açık ama bayat (sandık açılıp yeniden kapanmış) kayıt "geçersizleşti" ile kapatılır, sonra yeni kayıt
    /// eklenir. Onaylanan ve zaten onaylı sandıkların geçerli işareti olmayan AKTİF kontrol maddeleri (C-20) de işaretlenir:
    /// onay bütün aktif maddelerin işaretli olmasıdır. Maddeler işlemi yapan kullanıcı adına yazılır; onaylanan sandıkta onay hareketi,
    /// zaten onaylı sandıkta "Kalite Kontrol Maddeleri Tamamlandı" özet hareketi (sandık başına bir) izi taşır.
    /// </summary>
    internal sealed class SandikKaliteOnayIslemi(IUnitOfWork unitOfWork)
    {
        /// <summary>Bir sandıkta tek açık onay; eşzamanlı ikinci onay bu kısmi benzersiz indekse takılır.</summary>
        public const string AktifOnayIndeksi = "IX_SandikKaliteOnaylari_SandikId_Aktif";

        public async Task<SandikKaliteOnaySonucDto> OnaylaAsync(
            IReadOnlyCollection<Sandik> sandiklar, int kullaniciId, bool toplu, CancellationToken cancellationToken)
        {
            var repo = unitOfWork.GetRepository<SandikKaliteOnayi>();
            var sandikIdleri = sandiklar.Select(s => s.Id).ToList();
            var aciklar = (await repo.FindAsync(o =>
                    o.SandikId.HasValue && sandikIdleri.Contains(o.SandikId.Value) && o.KaldirmaTarihi == null))
                .ToList();

            // Onay anı, çağıranın aldığı sandık kilidinden sonra alınır (commit sonrası uzlaştırmanın kesimiyle sıralanır).
            var simdi = TurkeyTime.Now;
            var zatenOnayli = 0;
            var zatenOnayliIdler = new HashSet<int>();
            var bayatKapandi = false;
            var onaylanacaklar = new List<Sandik>();
            foreach (var sandik in sandiklar)
            {
                var sandiginAciklari = aciklar.Where(o => o.SandikId == sandik.Id).ToList();
                if (sandiginAciklari.Any(o => SandikKaliteOnayKurali.GecerliMi(o, sandik)))
                {
                    zatenOnayli++;
                    zatenOnayliIdler.Add(sandik.Id);
                    continue;
                }

                foreach (var bayat in sandiginAciklari)
                {
                    SandikKaliteOnayKurali.Kapat(bayat, SandikKaliteOnayKaldirmaTuru.Gecersizlesti, kullaniciId, simdi);
                    repo.Update(bayat);
                    bayatKapandi = true;
                }
                onaylanacaklar.Add(sandik);
            }

            // Zaten onaylı sandıkta da eksik madde işaretlenir (C-20; ör. maddelerden önceki onay).
            var maddeler = await new SandikKaliteMaddeIslemi(unitOfWork).EksikleriHazirlaAsync(sandiklar, kullaniciId, simdi);
            bayatKapandi |= maddeler.BayatKapandi;

            if (onaylanacaklar.Count == 0 && maddeler.Eklenecekler.Count == 0 && !bayatKapandi)
                return new SandikKaliteOnaySonucDto { ZatenOnayliSayisi = zatenOnayli };

            // Bayat kaydın kapanışı önce yazılır: aynı sandığın yeni açık kaydı kısmi benzersiz indekse ancak o zaman
            // sığar (tek kaydetmede komut sırası filtreli indeks için garanti değildir). İkisi aynı transaction'dadır.
            if (bayatKapandi)
                await unitOfWork.SaveChangesAsync(cancellationToken);

            var maddeRepo = unitOfWork.GetRepository<SandikKaliteKontrolMaddesi>();
            foreach (var madde in maddeler.Eklenecekler)
                await maddeRepo.AddAsync(madde);

            // Zaten onaylı sandıkta tamamlanan maddelerin izi: sandık başına tek özet hareket (onay hareketi yazılmaz).
            var hareketRepo = unitOfWork.GetRepository<HareketGecmisi>();
            foreach (var grup in maddeler.Eklenecekler.Where(m => zatenOnayliIdler.Contains(m.SandikId)).GroupBy(m => m.SandikId))
            {
                var sandik = sandiklar.First(s => s.Id == grup.Key);
                await hareketRepo.AddAsync(Hareket(sandik, kullaniciId, simdi, "Kalite Kontrol Maddeleri Tamamlandı",
                    $"Sandık {sandik.SandikNo}: onaylı sandığın {grup.Count()} kontrol maddesi işaretlendi " +
                    $"({string.Join("; ", grup.Select(m => m.MaddeBasligi))})."));
            }

            if (onaylanacaklar.Count == 0)
            {
                if (maddeler.Eklenecekler.Count > 0)
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                return new SandikKaliteOnaySonucDto { ZatenOnayliSayisi = zatenOnayli };
            }

            // Onaylanan sandıkların malzeme satırları (C-19) bu transaction'da okunur ve sayısı harekete yazılır. Okuma
            // yarış korumasıdır: malzeme kaydı da onay tablosunu okur; aynı sandığa eşzamanlı onay ile malzeme yazımından
            // (danışma kilidini bekleyenin anlık görüntüsü kilitten öncedir) sonra commit eden Serializable denetimiyle
            // 409 alır. Böylece onay, onaylanırken değişen bir malzeme listesiyle kalmaz.
            var onaylananIdler = onaylanacaklar.Select(s => s.Id).ToList();
            var malzemeSayilari = (await unitOfWork.GetRepository<SandikMalzemeKullanimi>()
                    .FindAsync(m => onaylananIdler.Contains(m.SandikId)))
                .GroupBy(m => m.SandikId)
                .ToDictionary(g => g.Key, g => g.Count());

            // Onaylar, eksik maddeler ve hareket kayıtları tek kaydetmede yazılır (toplu onayda sandık başına ayrı kaydetme yok).
            foreach (var sandik in onaylanacaklar)
            {
                await repo.AddAsync(new SandikKaliteOnayi
                {
                    ProjeId = sandik.ProjeId,
                    SandikId = sandik.Id,
                    SandikNo = sandik.SandikNo,
                    KapanmaTarihi = sandik.KapanmaTarihi,
                    OnaylayanKullaniciId = kullaniciId,
                    OnayTarihi = simdi
                });
                await hareketRepo.AddAsync(Hareket(sandik, kullaniciId, simdi,
                    toplu ? "Toplu Sandık Kalite Onayı" : "Sandık Kalite Onayı",
                    $"Sandık {sandik.SandikNo} kalite kontrolden onaylandı." +
                        (malzemeSayilari.TryGetValue(sandik.Id, out var malzemeSayisi) ? $" Malzeme: {malzemeSayisi} kalem." : string.Empty)));
            }
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return new SandikKaliteOnaySonucDto { OnaylananSayisi = onaylanacaklar.Count, ZatenOnayliSayisi = zatenOnayli };
        }

        private static HareketGecmisi Hareket(Sandik sandik, int kullaniciId, DateTime tarih, string islem, string aciklama) => new()
        {
            ProjeId = sandik.ProjeId,
            KullaniciId = kullaniciId,
            Tarih = tarih,
            ReferansTipi = "Sandik",
            ReferansId = sandik.Id.ToString(),
            ReferansMetni = $"No: {sandik.SandikNo}",
            Islem = islem,
            Aciklama = aciklama
        };
    }
}
